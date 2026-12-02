using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.Services.ApiModels;

/// <summary>
/// The usage source of a tracked provider's API model (FR.34.28-FR.34.33). Its usage id is the <c>api:&lt;slug&gt;</c> model id: the provider is
/// decided from the model's endpoint host (first <see cref="Constants.ApiModels.Usage.Providers"/> match), and the reading reports the provider's own
/// usage as the two plan bars (<see cref="UsageResult.FiveHour"/>/<see cref="UsageResult.SevenDay"/>) with <c>engine: "api"</c> and the model's
/// display name as <see cref="UsageResult.ProfileName"/>.
/// <list type="bullet">
/// <item><b>Venice</b> reports balances, so the service remembers a grow-only baseline per model (bundle and USD) and turns the balances into a
/// credits-left % (reset at <c>nextEpochBegins</c>) and a USD-used % that is cumulative (FR.34.29).</item>
/// <item><b>OpenRouter</b> reports dollar windows; the top/today and bottom/month bars carry <see cref="UsageWindowDto.UsedUsd"/> against the key
/// limit, falling back to <c>/credits</c> <c>total_credits</c> when <c>/key</c> has no limit (FR.34.30).</item>
/// <item>The provider key never leaves <see cref="IApiKeyStore"/>: each read is an authorized GET through
/// <see cref="IApiKeyStore.GetAuthorizedAsync"/>, which returns only the status and the body (FR.34.4, FR.34.26, FR.34.28).</item>
/// <item>The cache is per model, in memory only (the baseline lives only for the daemon run). A human-prompt send asks <see cref="NotifySend"/> to
/// invalidate and refetch, and <see cref="Start"/> polls every five minutes while a tracked session is running (FR.34.32). A failed read keeps the
/// last reading; a 401 stops retrying with the earlier reading frozen (FR.18.5).</item>
/// </list>
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ProviderUsageService : IEngineUsageSource, IDisposable
{
	private static readonly ILogger _log = Log.ForContext<ProviderUsageService>();

	private const string VeniceRateLimitsUrl = "https://api.venice.ai/api/v1/api_keys/rate_limits";
	private const string OpenRouterKeyUrl     = "https://openrouter.ai/api/v1/key";
	private const string OpenRouterCreditsUrl = "https://openrouter.ai/api/v1/credits";

	private readonly IApiKeyStore _keys;
	private readonly IApiModelRegistry _registry;
	private readonly ISessionRegistry _sessions;
	private readonly ISessionModelSettings _modelSettings;
	private readonly TimeProvider _time;

	private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
	private readonly ConcurrentDictionary<string, string> _trackedNodes = new(StringComparer.Ordinal);

	private CancellationTokenSource? _pollCts;
	private Task? _pollTask;

	public ProviderUsageService(
		IApiKeyStore keys,
		IApiModelRegistry registry,
		ISessionRegistry sessions,
		ISessionModelSettings modelSettings,
		TimeProvider? time = null)
	{
		_keys         = keys;
		_registry     = registry;
		_sessions     = sessions;
		_modelSettings = modelSettings;
		_time         = time ?? TimeProvider.System;
	}

	/// <inheritdoc />
	public event Action<string>? Changed;

	/// <inheritdoc />
	public bool Handles(string id) => IsTracked(id);

	/// <summary>True when <paramref name="id"/> is a defined id whose endpoint host is a tracked provider (FR.34.28).</summary>
	public bool IsTracked(string? id) => DetectProvider(_registry.Find(id)) != null;

	/// <summary>The tracked provider of a model's endpoint, by <see cref="Constants.ApiModels.Usage.Providers"/>; null for an untracked host.</summary>
	public static ProviderUsageProvider? DetectProvider(ApiModelDefinition? model)
	{
		if (model == null || !Uri.TryCreate(model.EndpointUrl, UriKind.Absolute, out var uri))
			return null;

		var host = uri.Host;
		foreach (var provider in Constants.ApiModels.Usage.Providers)
		{
			if (provider.Subdomain
				? host.Equals(provider.Host, StringComparison.OrdinalIgnoreCase)
				  || host.EndsWith("." + provider.Host, StringComparison.OrdinalIgnoreCase)
				: host.Equals(provider.Host, StringComparison.OrdinalIgnoreCase))
				return provider;
		}

		return null;
	}

	/// <summary>Starts the five-minute poll of running tracked sessions (FR.34.32). Idempotent.</summary>
	public void Start()
	{
		if (_pollTask != null)
			return;

		_pollCts = new CancellationTokenSource();
		_pollTask = RunPollingLoopAsync(_pollCts.Token);
	}

	/// <summary>
	/// A human-prompt send of <paramref name="nodeId"/> (the WPF send path and <c>session.send</c>): the node's <b>stored, resolved</b> model, when a
	/// tracked provider's, has its cache invalidated and refetched at once (FR.34.32). A Claude/GPT/local session, or a frozen 401, does nothing.
	/// </summary>
	public void NotifySend(string nodeId)
	{
		var node = _sessions.FindModelByNodeId(nodeId);
		if (node == null)
			return;

		var modelId = _modelSettings.ResolveSession(node).ModelId;
		if (!IsTracked(modelId))
			return;

		_trackedNodes[nodeId] = modelId!;
		var entry = _entries.GetOrAdd(modelId!, _ => new Entry());
		lock (entry)
		{
			if (entry.Unauthorized)
				return;

			entry.NextFetchAt = DateTimeOffset.MinValue;
			EnsureFetchLocked(modelId!, entry);
		}
	}

	/// <inheritdoc />
	public async Task<UsageResult> GetAsync(string modelId, CancellationToken cancellationToken)
	{
		var model   = _registry.Find(modelId) ?? throw new TdcpInvalidParamsException($"Unknown API model '{modelId}'.");
		var provider = DetectProvider(model);
		if (provider == null)
			throw new TdcpInvalidParamsException($"API model '{modelId}' is not a tracked provider.");

		var entry = _entries.GetOrAdd(modelId, _ => new Entry());
		Task? fetch = null;
		lock (entry)
		{
			if (!entry.Unauthorized && _time.GetUtcNow() >= entry.NextFetchAt)
			{
				fetch = EnsureFetchLocked(modelId, entry);
			}
			else if (entry.InFlight is { IsCompleted: false } inFlight)
			{
				fetch = inFlight;
			}
		}

		if (fetch != null)
			await Task.WhenAny(fetch, Task.Delay(Constants.ApiModels.Usage.FetchWait, cancellationToken)).ConfigureAwait(false);

		return Build(model, entry);
	}

	/// <summary>Drops the cache freshness of <paramref name="modelId"/>, so the next <see cref="GetAsync"/> refetches.</summary>
	public void Invalidate(string modelId)
	{
		var entry = _entries.GetOrAdd(modelId, _ => new Entry());
		lock (entry)
			entry.NextFetchAt = DateTimeOffset.MinValue;
	}

	/// <summary>
	/// The one way to fetch (FR.34.32): reuses the running fetch of the model or starts and stores a new one, so two fetches of one model never
	/// overlap (the Venice baseline merge relies on it). Must be called under <c>lock (entry)</c>. The task does not throw: every outcome is
	/// recorded in the entry.
	/// </summary>
	private Task EnsureFetchLocked(string modelId, Entry entry)
	{
		if (entry.InFlight is { IsCompleted: false } running)
			return running;

		return entry.InFlight = Task.Run(() => FetchCoreAsync(modelId), CancellationToken.None);
	}

	private async Task FetchCoreAsync(string modelId)
	{
		var model = _registry.Find(modelId);
		var entry = model == null ? null : _entries.GetOrAdd(modelId, _ => new Entry());
		if (model == null || entry == null)
			return;

		var provider = DetectProvider(model);
		if (provider == null)
			return;

		// A 401 freezes retries for the daemon run (FR.18.5): an earlier reading stays visible and nothing is fetched again.
		bool authorized;
		lock (entry)
		{
			authorized = !entry.Unauthorized;
		}
		if (!authorized)
			return;

		Snapshot? snapshot = null;
		var state        = UsageState.Unavailable;
		var unauthorized = false;

		try
		{
			snapshot = provider.Id == Constants.ApiModels.Usage.Venice
				? await ReadVeniceAsync(model).ConfigureAwait(false)
				: await ReadOpenRouterAsync(model).ConfigureAwait(false);

			state = snapshot != null ? UsageState.Ok : UsageState.Unavailable;
		}
		catch (UnauthorizedException)
		{
			state        = UsageState.Unauthorized;
			unauthorized = true;
			_log.Debug("Provider usage for {ModelId}: the provider rejected the key; the last reading is frozen", model.Id);
		}
		catch (Exception ex)
		{
			_log.Debug(ex, "The provider usage read for {ModelId} failed; the last reading is kept", model.Id);
		}

		var now     = _time.GetUtcNow();
		var changed = false;
		lock (entry)
		{
			entry.LastState = state;
			if (unauthorized)
				entry.Unauthorized = true;

			if (snapshot != null)
			{
				if (entry.Snapshot != null && provider.Id == Constants.ApiModels.Usage.Venice)
					snapshot.RaiseBaselineFrom(entry.Snapshot);

				entry.Snapshot  = snapshot;
				entry.FetchedAt = now;
				changed         = true;
			}

			// On success: cache for the poll interval. On failure: retry after a minute (the send trigger refetches regardless).
			entry.NextFetchAt = now + (unauthorized || state == UsageState.Ok
				? Constants.ApiModels.Usage.PollInterval
				: Constants.ApiModels.Usage.FailureRetry);
		}

		if (changed)
			Changed?.Invoke(model.Id);
	}

	private async Task RunPollingLoopAsync(CancellationToken ct)
	{
		using var timer = new PeriodicTimer(Constants.ApiModels.Usage.PollInterval, _time);
		try
		{
			while (await timer.WaitForNextTickAsync(ct))
			{
				foreach (var nodeId in _trackedNodes.Keys)
				{
					if (!_sessions.IsSessionRunning(nodeId))
						continue;

					// The stored model may have changed since the send (FR.34.28): a node no longer on a tracked model leaves the poll.
					var node    = _sessions.FindModelByNodeId(nodeId);
					var modelId = node == null ? null : _modelSettings.ResolveSession(node).ModelId;
					if (modelId == null || !IsTracked(modelId))
					{
						_trackedNodes.TryRemove(nodeId, out _);
						continue;
					}

					_trackedNodes[nodeId] = modelId;
					var entry = _entries.GetOrAdd(modelId, _ => new Entry());
					lock (entry)
					{
						if (entry.Unauthorized)
							continue;

						entry.NextFetchAt = DateTimeOffset.MinValue;
						EnsureFetchLocked(modelId, entry);
					}
				}
			}
		}
		catch (OperationCanceledException)
		{
		}
	}

	private async Task<Snapshot?> ReadVeniceAsync(ApiModelDefinition model)
	{
		var response = await _keys.GetAuthorizedAsync(model.ApiKeyName, VeniceRateLimitsUrl, CancellationToken.None).ConfigureAwait(false);
		if (response.StatusCode == 401)
			throw new UnauthorizedException();
		if (response.StatusCode < 200 || response.StatusCode >= 300 || response.Body == null)
			return null;

		return VeniceBalance.Parse(response.Body) is { Valid: true } balance ? Snapshot.ForVenice(balance) : null;
	}

	private async Task<Snapshot?> ReadOpenRouterAsync(ApiModelDefinition model)
	{
		var keyResponse = await _keys.GetAuthorizedAsync(model.ApiKeyName, OpenRouterKeyUrl, CancellationToken.None).ConfigureAwait(false);
		if (keyResponse.StatusCode == 401)
			throw new UnauthorizedException();
		if (keyResponse.StatusCode < 200 || keyResponse.StatusCode >= 300 || keyResponse.Body == null)
			return null;

		var key = OpenRouterKey.Parse(keyResponse.Body);
		if (!key.Valid)
			return null;

		if (key.Limit == null)
		{
			var creditsResponse = await _keys.GetAuthorizedAsync(model.ApiKeyName, OpenRouterCreditsUrl, CancellationToken.None).ConfigureAwait(false);
			if (creditsResponse.StatusCode == 401)
				throw new UnauthorizedException();
			if (creditsResponse.StatusCode >= 200 && creditsResponse.StatusCode < 300 && creditsResponse.Body != null)
			{
				var credits = OpenRouterCredits.Parse(creditsResponse.Body);
				if (credits.Valid)
					key.ApplyCreditsFallback(credits);
			}
		}

		return Snapshot.ForOpenRouter(key);
	}

	private UsageResult Build(ApiModelDefinition model, Entry entry)
	{
		Snapshot? snapshot;
		DateTimeOffset? fetched;
		UsageState state;
		bool unauthorized;
		bool inFlight;

		lock (entry)
		{
			snapshot = entry.Snapshot;
			fetched = entry.FetchedAt;
			unauthorized = entry.Unauthorized;
			state = entry.LastState;
			inFlight = entry.InFlight is { IsCompleted: false };
		}

		if (snapshot == null)
		{
			// A failed read is "unavailable" (FR.18.6), not "pending": only a running fetch is pending.
			var pending = inFlight;
			var effective = unauthorized ? UsageState.Unauthorized : pending ? UsageState.Pending : state;
			return new UsageResult(model.Id, model.DisplayName, effective, null, null, null, Constants.SessionEngines.Api);
		}

		var (top, bottom, text) = snapshot.Windows(_time);
		return new UsageResult(model.Id, model.DisplayName, UsageState.Ok, top, bottom, fetched, Constants.SessionEngines.Api, UsageText: text);
	}

	public void Dispose()
	{
		_pollCts?.Cancel();
		_pollCts?.Dispose();
	}

	private sealed class Entry
	{
		public Snapshot? Snapshot { get; set; }
		public DateTimeOffset? FetchedAt { get; set; }
		public UsageState LastState { get; set; } = UsageState.Unavailable;
		public DateTimeOffset NextFetchAt { get; set; } = DateTimeOffset.MinValue;
		public bool Unauthorized { get; set; }
		public Task? InFlight { get; set; }
	}

	private sealed class UnauthorizedException : Exception;

	// ---- parsers: tolerate a changed shape by reading only the members the feature needs ----

	private sealed class VeniceBalance
	{
		public bool Valid;
		public double? Bundle;
		public double? Usd;
		public DateTimeOffset? ResetsAt;

		public static VeniceBalance Parse(string body)
		{
			var result = new VeniceBalance();
			try
			{
				using var doc = JsonDocument.Parse(body);
				var data = doc.RootElement.GetProperty("data");
				if (data.TryGetProperty("balances", out var balances) && balances.ValueKind == JsonValueKind.Object)
				{
					if (balances.TryGetProperty("BUNDLED_CREDITS", out var bundle) && bundle.ValueKind == JsonValueKind.Number)
						result.Bundle = bundle.GetDouble();
					if (balances.TryGetProperty("USD", out var usd) && usd.ValueKind == JsonValueKind.Number)
						result.Usd = usd.GetDouble();
				}
				if (data.TryGetProperty("nextEpochBegins", out var epoch) && epoch.ValueKind == JsonValueKind.String)
					result.ResetsAt = DateTimeOffset.Parse(epoch.GetString()!);
				result.Valid = true;
			}
			catch (Exception ex)
			{
				_log.Debug("Venice rate_limits body could not be read: {Error}", ex.Message);
			}
			return result;
		}
	}

	private sealed class OpenRouterKey
	{
		public bool Valid;
		public decimal? UsedDaily;
		public decimal? UsedMonthly;
		public decimal? Usage;
		public decimal? Limit;
		public decimal? LimitRemaining;
		public DateTimeOffset? ResetsAt;
		public bool ResetsMonthly;

		public static OpenRouterKey Parse(string body)
		{
			var result = new OpenRouterKey();
			try
			{
				using var doc = JsonDocument.Parse(body);
				var data = doc.RootElement.GetProperty("data");
				result.UsedDaily      = Number(data, "usage_daily") ?? 0m;
				result.UsedMonthly    = Number(data, "usage_monthly") ?? 0m;
				result.Usage          = Number(data, "usage");
				result.Limit          = Number(data, "limit");
				result.LimitRemaining = Number(data, "limit_remaining");

				if (data.TryGetProperty("effective_budget", out var budget) && budget.ValueKind == JsonValueKind.Object)
				{
					if (budget.TryGetProperty("resets_at", out var resets) && resets.ValueKind == JsonValueKind.String)
						result.ResetsAt = DateTimeOffset.Parse(resets.GetString()!);
					result.ResetsMonthly = budget.TryGetProperty("reset_interval", out var interval)
						&& interval.ValueKind == JsonValueKind.String && interval.GetString() == "monthly";
				}

				result.Valid = true;
			}
			catch (Exception ex)
			{
				_log.Debug("OpenRouter /key body could not be read: {Error}", ex.Message);
			}
			return result;
		}

		public void ApplyCreditsFallback(OpenRouterCredits credits)
		{
			if (!credits.Valid || credits.TotalCredits == null)
				return;
			Limit           = credits.TotalCredits;
			LimitRemaining ??= credits.TotalUsage == null
				? credits.TotalCredits
				: Math.Max(0m, credits.TotalCredits.Value - credits.TotalUsage.Value);
		}

		private static decimal? Number(JsonElement element, string name) =>
			element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDecimal() : null;
	}

	private sealed class OpenRouterCredits
	{
		public bool Valid;
		public decimal? TotalCredits;
		public decimal? TotalUsage;

		public static OpenRouterCredits Parse(string body)
		{
			var result = new OpenRouterCredits();
			try
			{
				using var doc = JsonDocument.Parse(body);
				var data = doc.RootElement.GetProperty("data");
				if (data.TryGetProperty("total_credits", out var credits) && credits.ValueKind == JsonValueKind.Number)
					result.TotalCredits = credits.GetDecimal();
				if (data.TryGetProperty("total_usage", out var usage) && usage.ValueKind == JsonValueKind.Number)
					result.TotalUsage = usage.GetDecimal();
				result.Valid = true;
			}
			catch (Exception ex)
			{
				_log.Debug("OpenRouter /credits body could not be read: {Error}", ex.Message);
			}
			return result;
		}
	}

	private sealed class Snapshot
	{
		// Venice.
		public double? VeniceBundle;
		public double? VeniceBaseBundle;
		public double? VeniceUsd;
		public double? VeniceBaseUsd;
		public DateTimeOffset? VeniceResetsAt;

		// OpenRouter.
		public decimal? UsedDaily;
		public decimal? UsedMonthly;
		public decimal? Limit;
		public decimal? LimitRemaining;
		public DateTimeOffset? BudgetResetsAt;
		public bool BudgetResetsMonthly;

		public static Snapshot ForVenice(VeniceBalance balance) => new()
		{
			VeniceBundle     = balance.Bundle,
			VeniceBaseBundle = balance.Bundle,
			VeniceUsd        = balance.Usd,
			VeniceBaseUsd    = balance.Usd,
			VeniceResetsAt   = balance.ResetsAt,
		};

		public static Snapshot ForOpenRouter(OpenRouterKey key) => new()
		{
			UsedDaily          = key.UsedDaily ?? 0m,
			UsedMonthly        = key.UsedMonthly ?? 0m,
			Limit              = key.Limit,
			LimitRemaining     = key.LimitRemaining ?? (key.Limit != null ? key.Limit - (key.Usage ?? 0m) : (decimal?)null),
			BudgetResetsAt     = key.ResetsAt,
			BudgetResetsMonthly = key.ResetsMonthly,
		};

		/// <summary>Raises the grow-only baseline to an earlier reading's remembered amounts (FR.34.29), never lowering either side.</summary>
		public void RaiseBaselineFrom(Snapshot previous)
		{
			if (previous.VeniceBaseBundle is { } prevBundle)
				VeniceBaseBundle = VeniceBundle != null ? Math.Max(prevBundle, VeniceBundle.Value) : prevBundle;
			if (previous.VeniceBaseUsd is { } prevUsd)
				VeniceBaseUsd = VeniceUsd != null ? Math.Max(prevUsd, VeniceUsd.Value) : prevUsd;
		}

		/// <summary>The two windows and (currently not surfaced) the remaining-balance line of the reading (FR.34.29-FR.34.31).</summary>
		public (UsageWindowDto? Top, UsageWindowDto? Bottom, string? Text) Windows(TimeProvider time)
		{
			var now = time.GetUtcNow();

			if (UsedDaily != null || UsedMonthly != null || Limit != null || BudgetResetsAt != null || BudgetResetsMonthly)
				return OpenRouterWindows(now);

			return VeniceWindows(now);
		}

		private (UsageWindowDto? Top, UsageWindowDto? Bottom, string? Text) VeniceWindows(DateTimeOffset now)
		{
			var resets = VeniceResetsAt ?? now;
			var stale  = resets <= now;

			var baseBundle = VeniceBaseBundle ?? 0;
			var creditPct  = VeniceBundle is { } bundle && baseBundle > 0 ? bundle / baseBundle * 100.0 : 0.0;
			var bottom = new UsageWindowDto(Clamp(creditPct), resets, stale, Constants.ApiModels.Usage.CreditsLabel, null, null, null, IsCumulative: null);

			UsageWindowDto? top = null;
			if (VeniceUsd is { } usd)
			{
				var baseUsd = VeniceBaseUsd ?? 0;
				var usedPct = baseUsd > 0 ? (baseUsd - usd) / baseUsd * 100.0 : 0.0;
				top = new UsageWindowDto(Clamp(usedPct), resets, IsStale: false, Constants.ApiModels.Usage.UsdLabel, null, null, null, IsCumulative: true);
			}

			string? text = VeniceBundle is { } left
				? VeniceUsd is { } leftUsd
					? string.Format(CultureInfo.InvariantCulture, Constants.ApiModels.Usage.VeniceLineFormat, left, leftUsd)
					: string.Format(CultureInfo.InvariantCulture, Constants.ApiModels.Usage.VeniceLineCreditsOnlyFormat, left)
				: VeniceUsd is { } onlyUsd
					? string.Format(CultureInfo.InvariantCulture, Constants.ApiModels.Usage.VeniceLineUsdOnlyFormat, onlyUsd)
					: null;

			return (top, bottom, text);
		}

		private (UsageWindowDto? Top, UsageWindowDto? Bottom, string? Text) OpenRouterWindows(DateTimeOffset now)
		{
			var limit    = Limit;
			var todayPct = limit is { } l && l > 0 ? (double)((UsedDaily ?? 0m) / l) * 100.0 : 0.0;
			var monthPct = limit is { } l2 && l2 > 0 ? (double)((UsedMonthly ?? 0m) / l2) * 100.0 : 0.0;

			var todayResets  = NextUtcMidnight(now);
			var monthResets = BudgetResetsMonthly && BudgetResetsAt != null ? BudgetResetsAt.Value : EndOfUtcMonth(now);

			var top = new UsageWindowDto(Clamp(todayPct), todayResets, todayResets <= now, Constants.ApiModels.Usage.TodayLabel, null, null,
				UsedUsd: UsedDaily, IsCumulative: null);
			var bottom = new UsageWindowDto(Clamp(monthPct), monthResets, monthResets <= now, Constants.ApiModels.Usage.MonthLabel, null, null,
				UsedUsd: UsedMonthly, IsCumulative: null);

			var text = limit is { } remainingLimit
				? string.Format(CultureInfo.InvariantCulture, Constants.ApiModels.Usage.LimitLeftFormat,
					Math.Max(0m, LimitRemaining ?? remainingLimit - (UsedDaily ?? 0m)))
				: Constants.ApiModels.Usage.ConfirmLimitText;

			return (top, bottom, text);
		}

		private static double Clamp(double value)
		{
			if (double.IsNaN(value) || value < 0)
				return 0;
			return value > 100 ? 100 : value;
		}

		private static DateTimeOffset NextUtcMidnight(DateTimeOffset now)
		{
			var utc = now.UtcDateTime;
			return new DateTimeOffset(utc.Date.AddDays(1), TimeSpan.Zero);
		}

		private static DateTimeOffset EndOfUtcMonth(DateTimeOffset now)
		{
			var utc = now.UtcDateTime;
			var startOfMonth = new DateTime(utc.Year, utc.Month, 1, 0, 0, 0, DateTimeKind.Utc);
			return new DateTimeOffset(startOfMonth.AddMonths(1), TimeSpan.Zero);
		}
	}
}
