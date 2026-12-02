using System.Reflection;
using System.Text.Json.Nodes;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.UsageTracking;

/// <summary>
/// A fake of any interface by name: a handler per method name, every other method answers a default (a completed task, null, zero). The big
/// registry/engine interfaces are faked this way so a test names only the members the service under test reads.
/// </summary>
/// <remarks>Created by Claude</remarks>
public class ProxyFake<T> : DispatchProxy where T : class
{
	public Dictionary<string, Func<object?[], object?>> Handlers { get; } = new();

	public static T Create(out ProxyFake<T> fake)
	{
		var proxy = Create<T, ProxyFake<T>>();
		fake = (ProxyFake<T>)(object)proxy;
		return proxy;
	}

	protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
	{
		if (targetMethod == null)
			return null;

		if (Handlers.TryGetValue(targetMethod.Name, out var handler))
			return handler(args ?? []);

		var returnType = targetMethod.ReturnType;
		if (returnType == typeof(void))
			return null;
		if (returnType == typeof(Task))
			return Task.CompletedTask;
		if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
		{
			var inner = returnType.GetGenericArguments()[0];
			var value = inner.IsValueType ? Activator.CreateInstance(inner) : null;
			return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, [value]);
		}

		return returnType.IsValueType ? Activator.CreateInstance(returnType) : null;
	}
}

/// <summary>A clock whose time moves only by <see cref="Advance"/>, which also fires the periodic timers that come due (the usage poll).</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class TickingClock : TimeProvider
{
	private readonly List<TickTimer> _timers = [];
	private DateTimeOffset _now;

	public TickingClock(DateTimeOffset start) => _now = start;

	public override DateTimeOffset GetUtcNow() => _now;

	public override long GetTimestamp() => _now.Ticks;

	public override long TimestampFrequency => TimeSpan.TicksPerSecond;

	public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
	{
		var timer = new TickTimer(this, callback, state);
		timer.Change(dueTime, period);
		lock (_timers)
			_timers.Add(timer);
		return timer;
	}

	/// <summary>Moves the clock forward by <paramref name="by"/> and fires every timer that comes due, once per period.</summary>
	public void Advance(TimeSpan by)
	{
		_now += by;
		TickTimer[] timers;
		lock (_timers)
			timers = [.. _timers];
		foreach (var timer in timers)
			timer.FireIfDue(_now);
	}

	private sealed class TickTimer(TickingClock owner, TimerCallback callback, object? state) : ITimer
	{
		private DateTimeOffset? _due;
		private TimeSpan _period = Timeout.InfiniteTimeSpan;
		private bool _disposed;

		public bool Change(TimeSpan dueTime, TimeSpan period)
		{
			if (_disposed)
				return false;

			_due    = dueTime == Timeout.InfiniteTimeSpan ? null : owner._now + dueTime;
			_period = period;
			return true;
		}

		public void FireIfDue(DateTimeOffset now)
		{
			while (!_disposed && _due != null && _due <= now)
			{
				_due = _period == Timeout.InfiniteTimeSpan || _period == TimeSpan.Zero ? null : _due + _period;
				callback(state);
			}
		}

		public void Dispose() => _disposed = true;

		public ValueTask DisposeAsync()
		{
			_disposed = true;
			return ValueTask.CompletedTask;
		}
	}
}

/// <summary>
/// A key store that answers the provider GETs from a script and records them. It never hands out a key: <see cref="Load"/> fails the test,
/// so a service that read a key value would be caught (TC.AM.88).
/// </summary>
/// <remarks>Created by Claude</remarks>
internal sealed class ScriptedKeyStore : IApiKeyStore
{
	private readonly object _lock = new();
	private readonly List<(string Name, string Url)> _requests = [];

	/// <summary>The answer to a GET: by default a 404 with no body.</summary>
	public Func<string, string, ApiKeyStoreResponse> Handler { get; set; } = (_, _) => new ApiKeyStoreResponse(404, null);

	/// <summary>How many times a key value was asked for; must stay 0.</summary>
	public int Loads { get; private set; }

	public List<(string Name, string Url)> Requests
	{
		get
		{
			lock (_lock)
				return [.. _requests];
		}
	}

	public int Count(string urlPart) => Requests.Count(r => r.Url.Contains(urlPart, StringComparison.Ordinal));

	/// <summary>Answers every GET whose url contains <paramref name="urlPart"/> with <paramref name="status"/> and <paramref name="body"/>.</summary>
	public void Respond(string urlPart, int status, string? body)
	{
		var previous = Handler;
		Handler = (name, url) => url.Contains(urlPart, StringComparison.Ordinal) ? new ApiKeyStoreResponse(status, body) : previous(name, url);
	}

	/// <summary>Clears the script (every url answers 404).</summary>
	public void Reset() => Handler = (_, _) => new ApiKeyStoreResponse(404, null);

	public Task<ApiKeyStoreResponse> GetAuthorizedAsync(string name, string url, CancellationToken cancellationToken)
	{
		lock (_lock)
			_requests.Add((name, url));
		return Task.FromResult(Handler(name, url));
	}

	public IReadOnlyList<string> ListNames() => [];
	public bool Exists(string name) => true;

	public string? Load(string name)
	{
		Loads++;
		return null;
	}

	public void Save(string name, string value) => throw new NotSupportedException();
	public bool Delete(string name) => throw new NotSupportedException();
}

/// <summary>A fixed list of API model definitions as the usage service sees the registry.</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class FixedApiModels : IApiModelRegistry
{
	private readonly List<ApiModelDefinition> _models;

	public FixedApiModels(params ApiModelDefinition[] models) => _models = [.. models];

	public event EventHandler? Changed
	{
		add { }
		remove { }
	}

	public IReadOnlyList<ApiModelDefinition> GetAll() => _models;

	public ApiModelDefinition? Find(string? id) =>
		string.IsNullOrEmpty(id) ? null : _models.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

	public bool HasKey(ApiModelDefinition model) => true;
	public IReadOnlyList<ApiModelDefinition> UsingKey(string keyName) => _models.Where(m => m.ApiKeyName == keyName).ToList();
	public ApiModelDefinition Save(ApiModelDefinition model) => throw new NotSupportedException();
	public bool Delete(string id) => throw new NotSupportedException();
}

/// <summary>
/// Fixture P of TC.AM.02: <c>api:venice-4</c> (host api.venice.ai, key venice-test), <c>api:opr-deepseek</c> (host openrouter.ai, key or-test) and
/// an untracked <c>api:local-x</c>, over a fake key store, registry, model settings and clock.
/// </summary>
/// <remarks>Created by Claude</remarks>
internal sealed class UsageEnv : IDisposable
{
	public const string Venice = "api:venice-4";
	public const string OpenRouter = "api:opr-deepseek";
	public const string Untracked = "api:local-x";

	public static readonly DateTimeOffset Start = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

	private readonly object _lock = new();
	private readonly Dictionary<string, SessionNodeModel> _nodes = new();
	private readonly HashSet<string> _running = [];

	public ScriptedKeyStore Keys { get; } = new();
	public TickingClock Clock { get; } = new(Start);
	public FixedApiModels Models { get; }
	public ISessionRegistry Registry { get; }
	public ISessionModelSettings Settings { get; }
	public ProviderUsageService Service { get; }

	public UsageEnv()
	{
		Models = new FixedApiModels(
			Model(Venice, "Venice 4", "https://api.venice.ai/api/v1/chat/completions", "venice-test"),
			Model(OpenRouter, "OR DeepSeek", "https://openrouter.ai/api/v1/chat/completions", "or-test"),
			Model(Untracked, "Local X", "https://llm.example.com/v1/chat/completions", "local-test"));

		var registry = ProxyFake<ISessionRegistry>.Create(out var registryFake);
		registryFake.Handlers[nameof(ISessionRegistry.FindModelByNodeId)] = a =>
		{
			lock (_lock)
				return _nodes.GetValueOrDefault((string)a[0]!);
		};
		registryFake.Handlers[nameof(ISessionRegistry.IsSessionRunning)] = a =>
		{
			lock (_lock)
				return _running.Contains((string)a[0]!);
		};
		Registry = registry;

		var settings = ProxyFake<ISessionModelSettings>.Create(out var settingsFake);
		settingsFake.Handlers[nameof(ISessionModelSettings.ResolveSession)] = a => new SessionModelSettingsModel(((SessionNodeModel)a[0]!).ModelId, null);
		Settings = settings;

		Service = new ProviderUsageService(Keys, Models, Registry, Settings, Clock);
	}

	public void Dispose() => Service.Dispose();

	public static ApiModelDefinition Model(string id, string name, string url, string key) => new()
	{
		Id          = id,
		DisplayName = name,
		EndpointUrl = url,
		ModelName   = "m",
		ApiKeyName  = key,
		Tier        = 2,
	};

	/// <summary>Adds a session on the given stored model.</summary>
	public SessionNodeModel AddNode(string nodeId, string? modelId, bool running = false)
	{
		var node = new SessionNodeModel { NodeId = nodeId, Name = nodeId, FileName = nodeId + ".txt", ModelId = modelId };
		lock (_lock)
		{
			_nodes[nodeId] = node;
			if (running)
				_running.Add(nodeId);
		}

		return node;
	}

	public void SetRunning(string nodeId, bool running)
	{
		lock (_lock)
		{
			if (running)
				_running.Add(nodeId);
			else
				_running.Remove(nodeId);
		}
	}

	/// <summary>Fetches through <c>GetAsync</c>, which waits for the fetch it started.</summary>
	public Task<TessynDesktop.Models.Remote.UsageResult> Get(string modelId = Venice) => Service.GetAsync(modelId, CancellationToken.None);

	/// <summary>Moves the clock past the cache so the next <see cref="Get"/> refetches (without firing the poll timer: it is not started).</summary>
	public void Stale() => Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));

	// ---- scripted provider bodies (the shapes of docs/business-analysis/Provider-Usage_..., invented numbers) ----

	public const string VeniceUrlPart = "/api_keys/rate_limits";
	public const string OpenRouterKeyUrlPart = "/api/v1/key";
	public const string OpenRouterCreditsUrlPart = "/api/v1/credits";

	public static string VeniceBody(double? bundle, double? usd, string? nextEpoch = "2026-12-03T00:00:00.000Z")
	{
		var balances = new JsonObject { ["DIEM"] = 0 };
		if (usd != null)
			balances["USD"] = usd;
		if (bundle != null)
			balances["BUNDLED_CREDITS"] = bundle;

		var data = new JsonObject
		{
			["accessPermitted"] = true,
			["apiTier"]         = new JsonObject { ["id"] = "paid", ["isCharged"] = true },
			["balances"]        = balances,
			["keyExpiration"]   = null,
			["rateLimits"]      = new JsonArray(),
		};
		if (nextEpoch != null)
			data["nextEpochBegins"] = nextEpoch;

		return new JsonObject { ["data"] = data }.ToJsonString();
	}

	public static string OpenRouterKeyBody(decimal? limit, decimal? daily, decimal? monthly, string? budgetInterval = null, string? budgetResetsAt = null)
	{
		var data = new JsonObject
		{
			["label"]           = "sk-or-v1-abc...xyz",
			["limit"]           = limit,
			["usage"]           = 6.5m,
			["usage_daily"]     = daily,
			["usage_weekly"]    = 3m,
			["usage_monthly"]   = monthly,
			["effective_budget"] = new JsonObject
			{
				["scope"]          = "key_limit",
				["reset_interval"] = budgetInterval,
				["resets_at"]      = budgetResetsAt,
			},
		};
		return new JsonObject { ["data"] = data }.ToJsonString();
	}

	public static string OpenRouterCreditsBody(decimal? totalCredits, decimal? totalUsage = 6.5m) =>
		new JsonObject { ["data"] = new JsonObject { ["total_credits"] = totalCredits, ["total_usage"] = totalUsage } }.ToJsonString();

	/// <summary>Waits (real time) until <paramref name="condition"/> holds; false after the timeout.</summary>
	public static async Task<bool> Eventually(Func<bool> condition, int milliseconds = 5000)
	{
		var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
		while (DateTime.UtcNow < until)
		{
			if (condition())
				return true;
			await Task.Delay(20);
		}

		return condition();
	}
}
