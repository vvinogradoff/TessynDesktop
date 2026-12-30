namespace Tessyn.Web.Accounts;

/// <summary>How choosing a password through a mail link ended.</summary>
/// <remarks>Created by Claude</remarks>
public enum SetPasswordOutcome
{
	Approved,
	Pending,

	/// <summary>The link stays usable.</summary>
	WeakPassword,

	/// <summary>Unknown, used, replaced and expired links look the same.</summary>
	LinkExpired,

	/// <summary>No password could be hashed in time.</summary>
	Busy,
}
