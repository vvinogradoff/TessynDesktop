namespace Tessyn.Web.Push;

/// <remarks>Created by Claude</remarks>
public enum PushSendOutcome
{
	Delivered,

	/// <summary>The push service answered 404 or 410: the subscription is gone and must be dropped.</summary>
	Expired,

	Failed,
}
