using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.Services;

/// <summary>The queue strip (FR.12.40): what waits or is held for a session, and Remove, Send now, Deliver now and Discard. Web-callable.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class SessionQueueRpcModule : IRemoteRpcModule
{
	private readonly ISessionRegistry _registry;
	private readonly ISessionStopService _stop;

	public SessionQueueRpcModule(ISessionRegistry registry, ISessionStopService stop)
	{
		_registry = registry;
		_stop     = stop;
	}

	/// <inheritdoc />
	public void Register(TdcpMethodRegistry registry)
	{
		registry.AddSync(Constants.Remote.Methods.SessionQueueGet, p => _stop.GetQueue(NodeId(p)), remoteCallable: true);
		registry.AddSync(Constants.Remote.Methods.SessionQueueRemove,
			p => new SessionQueueRemoveResult(_stop.Remove(NodeId(p), ItemId(p))), remoteCallable: true);
		registry.Add(Constants.Remote.Methods.SessionQueueSendNow,
			async (p, _) => new SessionQueueSendNowResult(await _stop.SendNowAsync(NodeId(p), ItemId(p))), remoteCallable: true);
		registry.AddSync(Constants.Remote.Methods.SessionQueueDeliver,
			p => new SessionQueueDeliverResult(_stop.Deliver(NodeId(p), ItemId(p))), remoteCallable: true);
		registry.AddSync(Constants.Remote.Methods.SessionQueueDiscard,
			p => new SessionQueueDiscardResult(_stop.Discard(NodeId(p), ItemId(p))), remoteCallable: true);
	}

	private string NodeId(JsonNode? @params) => RemoteSessionLookup.Require(_registry, TdcpParams.RequireString(@params, "nodeId")).NodeId;

	private static string ItemId(JsonNode? @params) => TdcpParams.RequireString(@params, "itemId");
}
