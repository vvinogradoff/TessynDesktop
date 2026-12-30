namespace Tessyn.Web.Accounts;

/// <summary>What the account side may do to an account's open connections. Always change the account first, then disconnect: a peer that comes back is then refused.</summary>
/// <remarks>Created by Claude</remarks>
public interface IAccountConnections
{
	bool IsDesktopOnline(string accountId);

	/// <summary>Ends every open browser stream of the account and forgets its notification addresses (signed out, new password, suspended).</summary>
	void DisconnectBrowsers(string accountId);

	/// <summary>Ends the desktop's link (new link token, suspended).</summary>
	void DisconnectDesktop(string accountId);

	/// <summary>Both, and drops everything that is held for the account (deleted).</summary>
	void Forget(string accountId);
}
