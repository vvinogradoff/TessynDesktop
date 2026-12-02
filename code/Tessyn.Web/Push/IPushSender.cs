using Tessyn.Web.Models;

namespace Tessyn.Web.Push;

/// <summary>Delivers one notification to one subscription. Never throws: a failure is an outcome.</summary>
/// <remarks>Created by Claude</remarks>
public interface IPushSender
{
	Task<PushSendOutcome> SendAsync(StoredPushSubscription subscription, PushMessage message, CancellationToken cancellationToken);
}
