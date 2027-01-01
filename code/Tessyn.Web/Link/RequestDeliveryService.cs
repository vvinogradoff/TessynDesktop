using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Tessyn.Web.Models;
using Tessyn.Web.Options;

namespace Tessyn.Web.Link;

/// <summary>
/// Delivers mutating browser requests to the desktop in the background: the browser is answered at once ("accepted"), the
/// relay then forwards the call (with the browser's request id, so the desktop runs it once) and retries while the link is
/// offline or the desktop does not answer in time. Progress goes to every browser as a <c>request.progress</c> event, and the
/// outcome is kept for a while for <c>GET /api/requests/{id}</c> (a browser that missed the event asks there).
/// The remembered requests of an account are limited in number and in the size of their outcomes (FR.38.22).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class RequestDeliveryService : IDisposable
{
	private readonly DaemonLinkHub _hub;
	private readonly WireJson _json;
	private readonly IOptions<TessynWebOptions> _options;
	private readonly TimeProvider _time;
	private readonly ILogger<RequestDeliveryService> _logger;
	private readonly CancellationTokenSource _stop;
	// Taken once: a delivery that starts after the service was disposed still sees that it has to stop.
	private readonly CancellationToken _stopping;
	private readonly object _gate = new();
	private readonly ConcurrentDictionary<string, DeliveryEntry> _entries = new(StringComparer.Ordinal);

	public RequestDeliveryService(
		DaemonLinkHub hub,
		WireJson json,
		IOptions<TessynWebOptions> options,
		TimeProvider time,
		IHostApplicationLifetime lifetime,
		ILogger<RequestDeliveryService> logger)
	{
		_hub = hub;
		_json = json;
		_options = options;
		_time = time;
		_logger = logger;
		_stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
		_stopping = _stop.Token;
	}

	public static bool IsValidRequestId(string? requestId)
	{
		if (string.IsNullOrEmpty(requestId) || requestId.Length > Constants.Delivery.MaxRequestIdLength)
			return false;

		return requestId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
	}

	public bool IsEmpty => _entries.IsEmpty;

	/// <summary>
	/// Takes a request for delivery and returns at once. A request id seen before returns its current state and is not delivered again.
	/// Null when as many requests as allowed are still unfinished, or their params together would get too large.
	/// </summary>
	public RequestProgress? Accept(string requestId, string method, JsonElement? requestParams)
	{
		Sweep();
		var maxAttempts = Math.Max(1, _options.Value.Delivery.MaxAttempts);
		DeliveryEntry entry;
		lock (_gate)
		{
			if (_entries.TryGetValue(requestId, out var known))
				return known.Snapshot();

			entry = new DeliveryEntry(requestId, method, requestParams?.Clone(), maxAttempts);
			if (_entries.Values.Sum(e => (long)e.ParamsChars) + entry.ParamsChars > Constants.Limits.UnfinishedParamsChars)
				return null;

			if (_entries.Count >= Constants.Limits.MaxRememberedRequests && !DropOldestFinished())
				return null;

			_entries[requestId] = entry;
		}

		_ = Task.Run(() => DeliverAsync(entry));
		return entry.Snapshot();
	}

	public RequestProgress? Find(string requestId)
	{
		Sweep();
		return _entries.TryGetValue(requestId, out var entry) ? entry.Snapshot() : null;
	}

	/// <summary>Stops every unfinished delivery (the account is deleted).</summary>
	public void Cancel()
	{
		_stop.Cancel();
	}

	public void Dispose()
	{
		_stop.Dispose();
	}

	/// <summary>Forgets outcomes that are older than they are kept for.</summary>
	public void Sweep()
	{
		var cutoff = _time.GetUtcNow() - TimeSpan.FromMinutes(_options.Value.Delivery.OutcomeMinutes);
		foreach (var (id, entry) in _entries)
		{
			if (entry.FinishedAt is { } finished && finished < cutoff)
				_entries.TryRemove(id, out _);
		}
	}

	private async Task DeliverAsync(DeliveryEntry entry)
	{
		var stopping = _stopping;
		try
		{
			for (var attempt = 1; attempt <= entry.MaxAttempts; attempt++)
			{
				if (attempt == 1)
					Report(entry, Constants.Delivery.StateForwarding, attempt);

				stopping.ThrowIfCancellationRequested();
				var outcome = await _hub.SendAsync(entry.Method, entry.Params, stopping, null, entry.RequestId).ConfigureAwait(false);
				if (!outcome.IsError)
				{
					Report(entry, Constants.Delivery.StateDone, attempt, result: ParseResult(outcome.ResultJson));
					return;
				}

				var error = ParseError(outcome.ErrorJson!);
				var retryable = error.Code is Constants.JsonRpc.DaemonOffline or Constants.JsonRpc.DaemonTimeout or Constants.JsonRpc.TooManyRequests;
				if (!retryable || attempt == entry.MaxAttempts)
				{
					Report(entry, Constants.Delivery.StateFailed, attempt, error: error);
					return;
				}

				_logger.LogInformation("Request {RequestId} ({Method}) attempt {Attempt} failed with {Code}; retrying", entry.RequestId, entry.Method, attempt, error.Code);
				Report(entry, Constants.Delivery.StateRetrying, attempt + 1);
				await Task.Delay(BackoffBefore(attempt + 1), _time, stopping).ConfigureAwait(false);
			}
		}
		catch (OperationCanceledException)
		{
			Report(entry, Constants.Delivery.StateFailed, 0, error: new JsonRpcErrorBody(Constants.JsonRpc.DaemonOffline, Constants.Delivery.ShuttingDownMessage));
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Delivery of request {RequestId} ({Method}) failed unexpectedly", entry.RequestId, entry.Method);
			Report(entry, Constants.Delivery.StateFailed, 0, error: new JsonRpcErrorBody(Constants.JsonRpc.InvalidRequest, ex.Message));
		}
	}

	private void Report(DeliveryEntry entry, string state, int attempt, JsonElement? result = null, JsonRpcErrorBody? error = null)
	{
		var progress = entry.Advance(state, attempt, result, error, _time.GetUtcNow());
		if (progress is null)
			return;

		if (state is Constants.Delivery.StateDone or Constants.Delivery.StateFailed)
			TrimOutcomes();

		_hub.PublishJson(Constants.Notifications.RequestProgress, _json.Serialize(progress));
	}

	private void TrimOutcomes()
	{
		lock (_gate)
		{
			while (_entries.Values.Sum(e => (long)e.OutcomeChars) > Constants.Limits.RememberedResultChars && DropOldestFinished())
			{
			}
		}
	}

	private bool DropOldestFinished()
	{
		var oldest = _entries.Values.Where(e => e.FinishedAt is not null).MinBy(e => e.FinishedAt);
		return oldest is not null && _entries.TryRemove(oldest.RequestId, out _);
	}

	/// <summary>The wait before attempt <paramref name="attempt"/> (1-based); the configured list repeats its last value.</summary>
	private TimeSpan BackoffBefore(int attempt)
	{
		var configured = _options.Value.Delivery.BackoffSeconds;
		var seconds = configured.Length > 0 ? configured : Constants.Delivery.DefaultBackoffSeconds;
		return TimeSpan.FromSeconds(seconds[Math.Min(attempt - 1, seconds.Length - 1)]);
	}

	private static JsonElement ParseResult(string? resultJson)
	{
		using var document = JsonDocument.Parse(resultJson ?? "null");
		return document.RootElement.Clone();
	}

	private static JsonRpcErrorBody ParseError(string errorJson)
	{
		using var document = JsonDocument.Parse(errorJson);
		var root = document.RootElement;
		var code = root.TryGetProperty("code", out var c) && c.TryGetInt32(out var parsed) ? parsed : Constants.JsonRpc.InvalidRequest;
		var message = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString()! : string.Empty;
		return new JsonRpcErrorBody(code, message);
	}
}
