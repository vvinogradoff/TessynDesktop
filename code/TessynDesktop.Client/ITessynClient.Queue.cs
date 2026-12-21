using TessynDesktop.Models.Remote;

namespace TessynDesktop.Client;

/// <summary>The queue strip of a session (FR.12.40, <c>session.queue.*</c>); the <c>session.queue.changed</c> event says when to read it again.</summary>
public partial interface ITessynClient
{
	/// <summary><c>session.queue.get</c>: the queued rows in run order, then the held ones.</summary>
	Task<SessionQueueResult> SessionQueueGetAsync(string nodeId, CancellationToken cancellationToken = default);

	/// <summary><c>session.queue.remove</c>: cancels one queued message.</summary>
	Task<SessionQueueRemoveResult> SessionQueueRemoveAsync(string nodeId, string itemId, CancellationToken cancellationToken = default);

	/// <summary><c>session.queue.sendNow</c>: injects the message into the running turn, or stops that turn and runs it next.</summary>
	Task<SessionQueueSendNowResult> SessionQueueSendNowAsync(string nodeId, string itemId, CancellationToken cancellationToken = default);

	/// <summary><c>session.queue.deliver</c>: releases the hold and delivers all held items.</summary>
	Task<SessionQueueDeliverResult> SessionQueueDeliverAsync(string nodeId, string itemId, CancellationToken cancellationToken = default);

	/// <summary><c>session.queue.discard</c>: deletes one held item.</summary>
	Task<SessionQueueDiscardResult> SessionQueueDiscardAsync(string nodeId, string itemId, CancellationToken cancellationToken = default);
}
