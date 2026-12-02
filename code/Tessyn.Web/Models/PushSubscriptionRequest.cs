namespace Tessyn.Web.Models;

/// <summary>The body of POST /api/push/subscribe: the browser's <c>PushSubscription.toJSON()</c>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class PushSubscriptionRequest
{
	public string? Endpoint { get; set; }
	public PushSubscriptionKeys? Keys { get; set; }
}
