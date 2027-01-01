namespace Tessyn.Web.Accounts;

/// <summary>Where an account stands between registration and use (FR.38). Only <see cref="Approved"/> can sign in or connect a desktop.</summary>
/// <remarks>Created by Claude</remarks>
public enum AccountStatus
{
	/// <summary>Registered, but nobody has opened the link in the confirmation mail yet. The account has no password.</summary>
	Unconfirmed,

	/// <summary>The address is confirmed; the administrator has not decided yet.</summary>
	PendingApproval,

	Approved,

	/// <summary>Refused by the administrator. The person is never told: everything looks like <see cref="PendingApproval"/>.</summary>
	Rejected,

	/// <summary>Was approved and has been shut out by the administrator.</summary>
	Suspended,
}
