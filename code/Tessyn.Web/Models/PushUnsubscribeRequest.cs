namespace Tessyn.Web.Models;

/// <summary>The body of POST /api/push/unsubscribe.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class PushUnsubscribeRequest
{
	public string? Endpoint { get; set; }
}
