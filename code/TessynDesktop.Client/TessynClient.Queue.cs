using TessynDesktop.Models.Remote;

namespace TessynDesktop.Client;

public sealed partial class TessynClient
{
	/// <inheritdoc />
	public Task<SessionQueueResult> SessionQueueGetAsync(string nodeId, CancellationToken cancellationToken = default) =>
		CallAsync<SessionQueueResult>(RemoteProtocol.Methods.SessionQueueGet, Params(("nodeId", Node(nodeId))), cancellationToken);

	/// <inheritdoc />
	public Task<SessionQueueRemoveResult> SessionQueueRemoveAsync(string nodeId, string itemId, CancellationToken cancellationToken = default) =>
		CallAsync<SessionQueueRemoveResult>(RemoteProtocol.Methods.SessionQueueRemove, Params(("nodeId", Node(nodeId)), ("itemId", Node(itemId))), cancellationToken);

	/// <inheritdoc />
	public Task<SessionQueueSendNowResult> SessionQueueSendNowAsync(string nodeId, string itemId, CancellationToken cancellationToken = default) =>
		CallAsync<SessionQueueSendNowResult>(RemoteProtocol.Methods.SessionQueueSendNow, Params(("nodeId", Node(nodeId)), ("itemId", Node(itemId))), cancellationToken);

	/// <inheritdoc />
	public Task<SessionQueueDeliverResult> SessionQueueDeliverAsync(string nodeId, string itemId, CancellationToken cancellationToken = default) =>
		CallAsync<SessionQueueDeliverResult>(RemoteProtocol.Methods.SessionQueueDeliver, Params(("nodeId", Node(nodeId)), ("itemId", Node(itemId))), cancellationToken);

	/// <inheritdoc />
	public Task<SessionQueueDiscardResult> SessionQueueDiscardAsync(string nodeId, string itemId, CancellationToken cancellationToken = default) =>
		CallAsync<SessionQueueDiscardResult>(RemoteProtocol.Methods.SessionQueueDiscard, Params(("nodeId", Node(nodeId)), ("itemId", Node(itemId))), cancellationToken);
}
