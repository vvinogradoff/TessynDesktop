using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.Extensions.Options;
using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.Options;
using Tessyn.Web.Push;

namespace Tessyn.Web.Link;

/// <summary>Hands out the relay of an account, made on first use. Endpoints reach a relay only through the account they have authenticated.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AccountRuntimes : IAccountConnections, IDisposable
{
	private readonly ConcurrentDictionary<string, Lazy<AccountRuntime>> _runtimes = new(StringComparer.Ordinal);
	private readonly IOptions<TessynWebOptions> _options;
	private readonly TimeProvider _time;
	private readonly WireJson _json;
	private readonly RemoteMethodAllowlist _allowlist;
	private readonly IPushSender _pushSender;
	private readonly PushSubscriptionStore _pushSubscriptions;
	private readonly IHostApplicationLifetime _lifetime;
	private readonly ILoggerFactory _loggers;

	public AccountRuntimes(
		IOptions<TessynWebOptions> options,
		TimeProvider time,
		WireJson json,
		RemoteMethodAllowlist allowlist,
		IPushSender pushSender,
		PushSubscriptionStore pushSubscriptions,
		IHostApplicationLifetime lifetime,
		ILoggerFactory loggers)
	{
		_options = options;
		_time = time;
		_json = json;
		_allowlist = allowlist;
		_pushSender = pushSender;
		_pushSubscriptions = pushSubscriptions;
		_lifetime = lifetime;
		_loggers = loggers;
	}

	/// <summary>Number of accounts whose desktop is connected now.</summary>
	public int OnlineDesktops => _runtimes.Values.Count(r => r.Value.Hub.IsOnline);

	public AccountRuntime For(Account account)
	{
		return For(account.Id);
	}

	/// <summary>The relay of the signed-in account; only for endpoints that require a sign-in.</summary>
	public AccountRuntime For(ClaimsPrincipal user)
	{
		return For(user.AccountId() ?? throw new InvalidOperationException("The caller is not signed in."));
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
		if (!_runtimes.TryRemove(accountId, out var removed))
			return;

		removed.Value.Hub.DropLink();
		removed.Value.Hub.EndSubscriptions();
		removed.Value.Dispose();
	}

	public void Dispose()
	{
		foreach (var runtime in _runtimes.Values)
			runtime.Value.Dispose();
	}

	private AccountRuntime For(string accountId)
	{
		return _runtimes.GetOrAdd(accountId, id => new Lazy<AccountRuntime>(() => Create(id))).Value;
	}

	private AccountRuntime? Find(string accountId)
	{
		return _runtimes.TryGetValue(accountId, out var runtime) ? runtime.Value : null;
	}

	private AccountRuntime Create(string accountId)
	{
		var hub = new DaemonLinkHub(_options, _time, _json, _allowlist, _loggers.CreateLogger<DaemonLinkHub>());
		return new AccountRuntime(
			accountId,
			hub,
			new RequestDeliveryService(hub, _json, _options, _time, _lifetime, _loggers.CreateLogger<RequestDeliveryService>()),
			new PushNotifier(accountId, _pushSender, _pushSubscriptions, _json, _time, _options, _loggers.CreateLogger<PushNotifier>()),
			new UploadLimiter(_options));
	}
}
