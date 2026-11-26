using System.Collections.Concurrent;
using Tessyn.Web.Models;
using Tessyn.Web.Push;

namespace Tessyn.Web.Tests.Support;

/// <summary>Records what would have been pushed; answers every send with a settable outcome.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class FakePushSender : IPushSender
{
	private readonly ConcurrentQueue<(StoredPushSubscription Subscription, PushMessage Message)> _sent = new();

	public PushSendOutcome Outcome { get; set; } = PushSendOutcome.Delivered;

	public bool Throws { get; set; }

	public IReadOnlyList<(StoredPushSubscription Subscription, PushMessage Message)> Sent => [.. _sent];

	public Task<PushSendOutcome> SendAsync(StoredPushSubscription subscription, PushMessage message, CancellationToken cancellationToken)
	{
		_sent.Enqueue((subscription, message));
		return Throws ? throw new InvalidOperationException("push service down") : Task.FromResult(Outcome);
	}

	public async Task<IReadOnlyList<(StoredPushSubscription Subscription, PushMessage Message)>> WaitForAsync(int count, TimeSpan? timeout = null)
	{
		var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
		while (_sent.Count < count && DateTime.UtcNow < until)
			await Task.Delay(20);

		return Sent;
	}
}
