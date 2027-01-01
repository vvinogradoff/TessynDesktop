namespace Tessyn.Web.Accounts;

/// <summary>How a decision of the administrator ended.</summary>
/// <remarks>Created by Claude</remarks>
public enum AdminActionOutcome
{
	Done,
	NotFound,

	/// <summary>The account is not in a status this change starts from.</summary>
	InvalidState,

	/// <summary>Nobody may shut out or delete themselves; administrators cannot be deleted at all.</summary>
	OwnAccount,
}
