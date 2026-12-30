using System.Text.Json;
using Microsoft.Extensions.Options;
using Tessyn.Web.Link;
using Tessyn.Web.Models;
using Tessyn.Web.Options;

namespace Tessyn.Web.Push;

/// <summary>
/// Turns the <c>attention.posted</c> of one account's daemon into Web Pushes to that account's subscriptions. Only critical, alert, ask and todo push, and only while the daemon
/// stamped <c>desktopAway</c> (the desktop shows its screensaver or is closed; a missing stamp pushes as before). More than
/// <see cref="PushOptions.BurstMaxIndividual"/> items inside <see cref="PushOptions.BurstWindowSeconds"/> are merged into one "N new Focus items".
/// A failure never reaches the relay: <see cref="OnAttentionPosted"/> neither throws nor waits for the delivery.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class PushNotifier : IDisposable
{
	private readonly string _accountId;
	private readonly IPushSender _sender;
	private readonly PushSubscriptionStore _store;
	private readonly WireJson _json;
	private readonly TimeProvider _time;
	private readonly PushOptions _options;
	private readonly ILogger<PushNotifier> _logger;
	private readonly object _gate = new();
	private readonly Queue<DateTimeOffset> _recent = new();
	private readonly List<PushMessage> _merged = [];
	private ITimer? _flush;

	public PushNotifier(string accountId, IPushSender sender, PushSubscriptionStore store, WireJson json, TimeProvider time, IOptions<TessynWebOptions> options, ILogger<PushNotifier> logger)
	{
		_accountId = accountId;
		_sender = sender;
		_store = store;
		_json = json;
		_time = time;
		_options = options.Value.Push;
		_logger = logger;
	}

	/// <summary>Handles the params of one <c>attention.posted</c>. Fire and forget.</summary>
	public void OnAttentionPosted(JsonElement? paramsElement)
	{
		try
		{
			if (paramsElement is not { ValueKind: JsonValueKind.Object } element)
				return;

			var posted = element.Deserialize<AttentionPostedParams>(_json.Options);
			var kind = posted?.Kind?.ToLowerInvariant();
			if (posted is null || kind is null || !Constants.Push.PushingKinds.Contains(kind) || string.IsNullOrWhiteSpace(posted.ItemId))
				return;

			// The user works at the desktop (no screensaver): the item is on screen there, so the phone stays quiet. A missing field is an older daemon.
			if (posted.DesktopAway == false)
				return;

			Enqueue(MessageFor(posted, kind));
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "attention.posted could not be turned into a push");
		}
	}

	public void Dispose()
	{
		lock (_gate)
		{
			_flush?.Dispose();
			_flush = null;
		}
	}

	private static PushMessage MessageFor(AttentionPostedParams posted, string kind)
	{
		var name = posted.SessionName?.Trim() ?? string.Empty;
		var heading = kind.ToUpperInvariant() + (name.Length == 0 ? string.Empty : Constants.Push.TitleSeparator + name);
		var tag = (posted.NodeId ?? string.Empty) + "/" + posted.ItemId;
		return new PushMessage(heading, posted.Title ?? string.Empty, tag, posted.NodeId, posted.ItemId, Constants.Push.HighUrgencyKinds.Contains(kind));
	}

	private void Enqueue(PushMessage message)
	{
		lock (_gate)
		{
			var now = _time.GetUtcNow();
			var window = TimeSpan.FromSeconds(_options.BurstWindowSeconds);
			while (_recent.Count > 0 && now - _recent.Peek() >= window)
				_recent.Dequeue();

			if (_recent.Count >= _options.BurstMaxIndividual)
			{
				_merged.Add(message);
				_flush ??= _time.CreateTimer(_ => Flush(), null, window, Timeout.InfiniteTimeSpan);
				return;
			}

			_recent.Enqueue(now);
		}

		Deliver(message);
	}

	private void Flush()
	{
		PushMessage message;
		lock (_gate)
		{
			_flush?.Dispose();
			_flush = null;
			if (_merged.Count == 0)
				return;

			message = _merged.Count == 1
				? _merged[0]
				: new PushMessage(Constants.Push.BatchTitle, string.Format(Constants.Push.BatchBodyFormat, _merged.Count), Constants.Push.BatchTag, null, null, _merged.Any(m => m.IsUrgent));
			_merged.Clear();
		}

		Deliver(message);
	}

	private void Deliver(PushMessage message)
	{
		_ = Task.Run(async () =>
		{
			try
			{
				foreach (var subscription in _store.GetAll(_accountId))
				{
					var outcome = await _sender.SendAsync(subscription, message, CancellationToken.None);
					if (outcome == PushSendOutcome.Expired)
						_store.Remove(_accountId, subscription.Endpoint);
				}
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "A push delivery failed");
			}
		});
	}
}
