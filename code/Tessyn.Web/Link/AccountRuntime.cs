using Tessyn.Web.Push;

namespace Tessyn.Web.Link;

/// <summary>
/// The relay of one account: its desktop link with the pending calls and the event buffer, its accepted requests, its notifications and its upload slots.
/// Nothing in here is shared with another account, which is what keeps accounts apart (FR.37.21).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class AccountRuntime : IDisposable
{
	public AccountRuntime(string accountId, DaemonLinkHub hub, RequestDeliveryService delivery, PushNotifier push, UploadLimiter uploads)
	{
		AccountId = accountId;
		Hub = hub;
		Delivery = delivery;
		Push = push;
		Uploads = uploads;
	}

	public string AccountId { get; }
	public DaemonLinkHub Hub { get; }
	public RequestDeliveryService Delivery { get; }
	public PushNotifier Push { get; }
	public UploadLimiter Uploads { get; }

	/// <summary>Requests that are using the relay now; only changed under the lock of <see cref="AccountRuntimes"/>.</summary>
	public int Leases { get; set; }

	/// <summary>Nothing uses the relay and it holds nothing.</summary>
	public bool IsIdle => Leases == 0 && Hub.IsIdle && Delivery.IsEmpty && Push.IsIdle && Uploads.IsIdle;

	/// <summary>Drops what is held for too long.</summary>
	public void Prune()
	{
		Hub.Prune();
		Delivery.Sweep();
	}

	public void Dispose()
	{
		Push.Dispose();
		Delivery.Dispose();
	}
}
