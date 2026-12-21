using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.Tests.Fakes;

public sealed partial class FakeTessynClient
{
	/// <summary>The queue of each session, as <c>session.queue.get</c> answers it; missing means empty.</summary>
	public Dictionary<string, SessionQueueResult> Queues { get; } = [];

	public Task<SessionQueueResult> SessionQueueGetAsync(string nodeId, CancellationToken cancellationToken = default)
	{
		Record("session.queue.get:" + nodeId);
		return Task.FromResult(Queues.TryGetValue(nodeId, out var queue) ? queue : new SessionQueueResult(nodeId, false, RemoteProtocol.SessionQueue.SendNowInterrupt, []));
	}

	public Task<SessionQueueRemoveResult> SessionQueueRemoveAsync(string nodeId, string itemId, CancellationToken cancellationToken = default)
	{
		Record($"session.queue.remove:{nodeId}:{itemId}");
		return Task.FromResult(new SessionQueueRemoveResult(true));
	}

	public Task<SessionQueueSendNowResult> SessionQueueSendNowAsync(string nodeId, string itemId, CancellationToken cancellationToken = default)
	{
		Record($"session.queue.sendNow:{nodeId}:{itemId}");
		return Task.FromResult(new SessionQueueSendNowResult(RemoteProtocol.SessionQueue.OutcomeInjected));
	}

	public Task<SessionQueueDeliverResult> SessionQueueDeliverAsync(string nodeId, string itemId, CancellationToken cancellationToken = default)
	{
		Record($"session.queue.deliver:{nodeId}:{itemId}");
		return Task.FromResult(new SessionQueueDeliverResult(true));
	}

	public Task<SessionQueueDiscardResult> SessionQueueDiscardAsync(string nodeId, string itemId, CancellationToken cancellationToken = default)
	{
		Record($"session.queue.discard:{nodeId}:{itemId}");
		return Task.FromResult(new SessionQueueDiscardResult(true));
	}
}
