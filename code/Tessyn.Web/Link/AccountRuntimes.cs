using System.Security.Claims;
using Microsoft.Extensions.Options;
using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.Options;
using Tessyn.Web.Push;

namespace Tessyn.Web.Link;

/// <summary>
/// Hands out the relay of an account, made on first use. Endpoints reach a relay only through the account they have authenticated, and hold it
/// with a lease while they use it; <see cref="Housekeep"/> removes the relays nobody uses and that hold nothing.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class AccountRuntimes : IAccountConnections, IDisposable
{
	private readonly object _gate = new();
	private readonly Dictionary<string, AccountRuntime> _runtimes = new(StringComparer.Ordinal);
	private readonly IOptions<TessynWebOptions> _options;
	private readonly TimeProvider _time;
	private readonly WireJson _json;
	private readonly RemoteMethodAllowlist _allowlist;
	private readonly IPushSender _pushSender;
	private readonly PushSubscriptionStore _pushSubscriptions;
	private readonly IHostApplicationLifetime _lifetime;
	private readonly BlobStore _blobs;
	private readonly ILoggerFactory _loggers;

	public AccountRuntimes(
		IOptions<TessynWebOptions> options,
		TimeProvider time,
		WireJson json,
		RemoteMethodAllowlist allowlist,
		IPushSender pushSender,
		PushSubscriptionStore pushSubscriptions,
		IHostApplicationLifetime lifetime,
		BlobStore blobs,
		ILoggerFactory loggers)
	{
		_options = options;
		_time = time;
		_json = json;
		_allowlist = allowlist;
		_pushSender = pushSender;
		_pushSubscriptions = pushSubscriptions;
		_lifetime = lifetime;
		_blobs = blobs;
		_loggers = loggers;
	}

	/// <summary>Number of accounts whose desktop is connected now.</summary>
	public int OnlineDesktops => Snapshot().Count(r => r.Hub.IsOnline);

	/// <summary>Number of relays held now.</summary>
	public int Count => Snapshot().Count;

	/// <summary>The relay as it is now. A request that goes on to use it takes a <see cref="Lease(Account)"/> instead.</summary>
	public AccountRuntime For(Account account)
	{
		lock (_gate)
			return GetOrCreateLocked(account.Id);
	}

	public RuntimeLease Lease(Account account)
	{
		return Lease(account.Id);
	}

	/// <summary>The relay of the signed-in account; only for endpoints that require a sign-in.</summary>
	public RuntimeLease Lease(ClaimsPrincipal user)
	{
		return Lease(user.AccountId() ?? throw new InvalidOperationException("The caller is not signed in."));
	}

	/// <summary>Drops what every relay holds for too long, and removes the relays that are then idle.</summary>
	public void Housekeep()
	{
		var retired = new List<AccountRuntime>();
		lock (_gate)
		{
			foreach (var runtime in _runtimes.Values)
			{
				runtime.Prune();
				if (runtime.IsIdle)
					retired.Add(runtime);
			}

			foreach (var runtime in retired)
				_runtimes.Remove(runtime.AccountId);
		}

		foreach (var runtime in retired)
			runtime.Dispose();
	}

	public bool IsDesktopOnline(string accountId)
	{
		return Find(accountId)?.Hub.IsOnline == true;
	}

	public void DisconnectBrowsers(string accountId)
	{
		_pushSubscriptions.RemoveAccount(accountId);
		Find(accountId)?.Hub.EndSubscriptions();
	}

	public void DisconnectDesktop(string accountId)
	{
		Find(accountId)?.Hub.DropLink();
	}

	public void Forget(string accountId)
	{
		_pushSubscriptions.RemoveAccount(accountId);
		AccountRuntime? removed;
		lock (_gate)
			_runtimes.Remove(accountId, out removed);

		if (removed is not null)
		{
			removed.Delivery.Cancel();
			removed.Hub.DropLink();
			removed.Hub.EndSubscriptions();
			removed.Dispose();
		}

		_blobs.DeleteAccount(accountId);
	}

	public void Dispose()
	{
		foreach (var runtime in Snapshot())
			runtime.Dispose();
	}

	private RuntimeLease Lease(string accountId)
	{
		AccountRuntime runtime;
		lock (_gate)
		{
			runtime = GetOrCreateLocked(accountId);
			runtime.Leases++;
		}

		return new RuntimeLease(runtime, () =>
		{
			lock (_gate)
				runtime.Leases--;
		});
	}

	private AccountRuntime GetOrCreateLocked(string accountId)
	{
		if (_runtimes.TryGetValue(accountId, out var runtime))
			return runtime;

		return _runtimes[accountId] = Create(accountId);
	}

	private AccountRuntime? Find(string accountId)
	{
		lock (_gate)
			return _runtimes.GetValueOrDefault(accountId);
	}

	private List<AccountRuntime> Snapshot()
	{
		lock (_gate)
			return [.. _runtimes.Values];
	}

	private AccountRuntime Create(string accountId)
	{
		var hub = new DaemonLinkHub(accountId, _options, _time, _json, _allowlist, _loggers.CreateLogger<DaemonLinkHub>());
		return new AccountRuntime(
			accountId,
			hub,
			new RequestDeliveryService(hub, _json, _options, _time, _lifetime, _loggers.CreateLogger<RequestDeliveryService>()),
			new PushNotifier(accountId, _pushSender, _pushSubscriptions, _json, _time, _options, _loggers.CreateLogger<PushNotifier>()),
			new UploadLimiter(_options));
	}
}
