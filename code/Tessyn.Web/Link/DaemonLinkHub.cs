using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Tessyn.Web.Models;
using Tessyn.Web.Options;

namespace Tessyn.Web.Link;

/// <summary>
/// Relay core of one account: its one daemon link, pending request map, browser event fan-out and the resume ring buffer.
/// Everything it holds is limited (FR.38.22). Event and request ids start at the current time in milliseconds, so those of a fresh relay (after a
/// restart, or after an idle one was removed) are above every earlier one: a browser that comes back with an earlier id is told to load again,
/// and a late reply of the desktop matches no call.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class DaemonLinkHub
{
	private readonly string _accountId;
	private readonly IOptions<TessynWebOptions> _options;
	private readonly TimeProvider _time;
	private readonly WireJson _json;
	private readonly RemoteMethodAllowlist _allowlist;
	private readonly ILogger<DaemonLinkHub> _logger;

	private readonly object _gate = new();
	private readonly Queue<BufferedEvent> _buffer = new();
	private readonly Dictionary<long, EventSubscription> _subscribers = new();
	private readonly ConcurrentDictionary<string, PendingRequest> _pending = new();

	private DaemonLink? _current;
	private DateTimeOffset _statusSince;
	private long _latestSeq;
	private long _bufferChars;
	private long _nextSubscriberId;
	private long _nextRequestId;

	public DaemonLinkHub(
		string accountId,
		IOptions<TessynWebOptions> options,
		TimeProvider time,
		WireJson json,
		RemoteMethodAllowlist allowlist,
		ILogger<DaemonLinkHub> logger)
	{
		_accountId = accountId;
		_options = options;
		_time = time;
		_json = json;
		_allowlist = allowlist;
		_logger = logger;
		_statusSince = time.GetUtcNow();
		_latestSeq = _statusSince.ToUnixTimeMilliseconds();
		_nextRequestId = _latestSeq;
	}

	public bool IsOnline
	{
		get
		{
			lock (_gate)
				return _current is not null;
		}
	}

	/// <summary>Nothing is connected, waiting or buffered: the relay can be dropped.</summary>
	public bool IsIdle
	{
		get
		{
			lock (_gate)
				return _current is null && _subscribers.Count == 0 && _buffer.Count == 0 && _pending.IsEmpty;
		}
	}

	/// <summary>Drops buffered events that are too old, also when no new event comes.</summary>
	public void Prune()
	{
		lock (_gate)
			PruneLocked();
	}

	/// <summary>Registers a new daemon link; a previous link is superseded (completed, its pending requests failed).</summary>
	public DaemonLink Connect(string daemonName)
	{
		var name = SanitizeName(daemonName);
		DaemonLink? old;
		DaemonLink link;
		List<EventSubscription>? slow;
		lock (_gate)
		{
			old = _current;
			link = new DaemonLink(name, _time.GetUtcNow());
			_current = link;
			_statusSince = link.Since;
			PublishLocked(Constants.Notifications.LinkStatus, _json.Serialize(new LinkStatusParams(true, _statusSince)), out slow);
		}

		End(slow);

		if (old is not null)
		{
			old.Complete();
			FailPending(old);
			_logger.LogInformation("Desktop of account {AccountId} superseded by a new connection", _accountId);
		}
		else
		{
			_logger.LogInformation("Desktop of account {AccountId} connected", _accountId);
		}

		return link;
	}

	/// <summary>Called when a link's stream ends; a superseded link is ignored.</summary>
	public void Disconnect(DaemonLink link)
	{
		var wasCurrent = false;
		List<EventSubscription>? slow = null;
		lock (_gate)
		{
			if (ReferenceEquals(_current, link))
			{
				wasCurrent = true;
				_current = null;
				_statusSince = _time.GetUtcNow();
				PublishLocked(Constants.Notifications.LinkStatus, _json.Serialize(new LinkStatusParams(false, _statusSince)), out slow);
			}
		}

		End(slow);
		link.Complete();
		FailPending(link);
		if (wasCurrent)
			_logger.LogInformation("Desktop of account {AccountId} disconnected", _accountId);
	}

	/// <summary>Ends the current daemon link, if any. The daemon connects again, and is then checked again.</summary>
	public void DropLink()
	{
		DaemonLink? link;
		lock (_gate)
			link = _current;

		if (link is not null)
			Disconnect(link);
	}

	/// <summary>Sends a request to the daemon and waits for its reply, honouring the per-method timeout.</summary>
	/// <remarks>The request is queued before this returns, and the returned task does not hold on to the params.</remarks>
	public Task<RpcOutcome> SendAsync(string method, JsonElement? paramsElement, CancellationToken cancellationToken, TimeSpan? timeout = null, string? requestId = null)
	{
		PendingRequest pending;
		lock (_gate)
		{
			if (_current is null)
				return Task.FromResult(_json.ErrorOutcome(Constants.JsonRpc.DaemonOffline, Constants.JsonRpc.DaemonOfflineMessage));

			if (_pending.Count >= Constants.Limits.MaxCallsInFlight)
				return Task.FromResult(_json.ErrorOutcome(Constants.JsonRpc.TooManyRequests, Constants.JsonRpc.TooManyRequestsMessage));

			var id = "r-" + Interlocked.Increment(ref _nextRequestId);
			pending = new PendingRequest(id, _current);
			_pending[id] = pending;
			var frame = _json.BuildRequestFrame(id, method, paramsElement, requestId);
			if (!_current.TryEnqueue(frame))
			{
				_pending.TryRemove(id, out _);
				return Task.FromResult(_json.ErrorOutcome(Constants.JsonRpc.DaemonOffline, Constants.JsonRpc.DaemonOfflineMessage));
			}
		}

		return AwaitReplyAsync(pending, method, timeout, cancellationToken);
	}

	private async Task<RpcOutcome> AwaitReplyAsync(PendingRequest pending, string method, TimeSpan? timeout, CancellationToken cancellationToken)
	{
		var link = _options.Value.Link;
		var seconds = _allowlist.IsLong(method) ? link.LongRequestTimeoutSeconds : link.RequestTimeoutSeconds;
		try
		{
			return await pending.Completion.Task.WaitAsync(timeout ?? TimeSpan.FromSeconds(seconds), cancellationToken).ConfigureAwait(false);
		}
		catch (TimeoutException)
		{
			_pending.TryRemove(pending.Id, out _);
			_logger.LogWarning("Daemon request {Id} ({Method}) timed out", pending.Id, method);
			return _json.ErrorOutcome(Constants.JsonRpc.DaemonTimeout, Constants.JsonRpc.DaemonTimeoutMessage);
		}
		catch (OperationCanceledException)
		{
			_pending.TryRemove(pending.Id, out _);
			throw;
		}
	}

	/// <summary>Completes a pending request with the daemon's reply; unknown ids (late replies) are ignored.</summary>
	public bool CompleteReply(string id, RpcOutcome outcome)
	{
		if (!_pending.TryRemove(id, out var pending))
			return false;

		return pending.Completion.TrySetResult(outcome);
	}

	/// <summary>Records a daemon notification and fans it out to browsers.</summary>
	public long Publish(string method, JsonElement? paramsElement)
	{
		// Re-serialise (compact) so no raw newline can ever break SSE framing.
		string? paramsJson = paramsElement is { ValueKind: not JsonValueKind.Undefined } p ? JsonSerializer.Serialize(p) : null;
		return PublishJson(method, paramsJson);
	}

	/// <summary>Records a server-made notification (already compact JSON) and fans it out to browsers.</summary>
	public long PublishJson(string method, string? paramsJson)
	{
		long seq;
		List<EventSubscription>? slow;
		lock (_gate)
			seq = PublishLocked(method, paramsJson, out slow);

		End(slow);
		return seq;
	}

	/// <summary>
	/// Subscribes a browser; the initial frames are link.status, then resync or the replayed events.
	/// With the most streams already open, the oldest one ends.
	/// </summary>
	public EventSubscription Subscribe(long? lastEventId)
	{
		EventSubscription? oldest = null;
		EventSubscription subscription;
		lock (_gate)
		{
			PruneLocked();
			var initial = new List<BrowserFrame>
			{
				new(null, _json.BuildNotificationFrame(Constants.Notifications.LinkStatus, _json.Serialize(CurrentStatusLocked()))),
			};

			if (lastEventId.HasValue)
				AddResumeFramesLocked(initial, lastEventId.Value);

			if (_subscribers.Count >= Constants.Limits.MaxBrowserStreams)
			{
				oldest = _subscribers[_subscribers.Keys.Min()];
				_subscribers.Remove(oldest.Id);
			}

			subscription = new EventSubscription(++_nextSubscriberId, initial);
			_subscribers[subscription.Id] = subscription;
		}

		oldest?.End();
		return subscription;
	}

	public void Unsubscribe(EventSubscription subscription)
	{
		lock (_gate)
			_subscribers.Remove(subscription.Id);

		subscription.Complete();
	}

	/// <summary>Ends every browser stream. The browsers connect again, and are then checked again.</summary>
	public void EndSubscriptions()
	{
		List<EventSubscription> ended;
		lock (_gate)
		{
			ended = [.. _subscribers.Values];
			_subscribers.Clear();
		}

		End(ended);
	}

	private static void End(List<EventSubscription>? subscriptions)
	{
		foreach (var subscription in subscriptions ?? [])
			subscription.End();
	}

	private void AddResumeFramesLocked(List<BrowserFrame> initial, long lastEventId)
	{
		if (lastEventId == _latestSeq)
			return;

		var firstBuffered = _buffer.Count > 0 ? _buffer.Peek().Seq : _latestSeq + 1;
		var needsResync = lastEventId > _latestSeq || firstBuffered > lastEventId + 1;
		if (needsResync)
		{
			initial.Add(new BrowserFrame(_latestSeq, _json.BuildNotificationFrame(Constants.Notifications.Resync, "{}")));
			return;
		}

		foreach (var buffered in _buffer)
		{
			if (buffered.Seq > lastEventId)
				initial.Add(new BrowserFrame(buffered.Seq, buffered.Data));
		}
	}

	private LinkStatusParams CurrentStatusLocked()
	{
		return new LinkStatusParams(_current is not null, _statusSince);
	}

	/// <param name="slow">Subscribers that can't keep up; the caller ends them once the lock is released.</param>
	private long PublishLocked(string method, string? paramsJson, out List<EventSubscription>? slow)
	{
		var seq = ++_latestSeq;
		var data = _json.BuildNotificationFrame(method, paramsJson);
		if (data.Length > Constants.Limits.MaxEventChars)
		{
			// Too big to keep: whoever resumes from before this id, and everyone listening now, loads again instead.
			_buffer.Clear();
			_bufferChars = 0;
			data = _json.BuildNotificationFrame(Constants.Notifications.Resync, "{}");
		}
		else
		{
			_buffer.Enqueue(new BufferedEvent(seq, _time.GetUtcNow(), data));
			_bufferChars += data.Length;
			PruneLocked();
		}

		var frame = new BrowserFrame(seq, data);
		slow = null;
		foreach (var subscriber in _subscribers.Values)
		{
			if (subscriber.TryPush(frame))
				continue;

			slow ??= new List<EventSubscription>();
			slow.Add(subscriber);
		}

		if (slow is null)
			return seq;

		foreach (var subscriber in slow)
			_subscribers.Remove(subscriber.Id);

		return seq;
	}

	private void PruneLocked()
	{
		var link = _options.Value.Link;
		var cutoff = _time.GetUtcNow() - TimeSpan.FromMinutes(link.RingBufferMinutes);
		while (_buffer.Count > 0 && (_buffer.Count > link.RingBufferEvents || _bufferChars > Constants.Limits.RingBufferChars || _buffer.Peek().At < cutoff))
			_bufferChars -= _buffer.Dequeue().Data.Length;
	}

	private void FailPending(DaemonLink link)
	{
		var offline = _json.ErrorOutcome(Constants.JsonRpc.DaemonOffline, Constants.JsonRpc.DaemonOfflineMessage);
		foreach (var pending in _pending.Values)
		{
			if (!ReferenceEquals(pending.Link, link))
				continue;

			if (_pending.TryRemove(pending.Id, out var removed))
				removed.Completion.TrySetResult(offline);
		}
	}

	private static string SanitizeName(string name)
	{
		var cleaned = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
		if (cleaned.Length > Constants.Limits.DaemonNameMaxLength)
			cleaned = cleaned[..Constants.Limits.DaemonNameMaxLength];

		return cleaned.Length == 0 ? "unknown" : cleaned;
	}
}
