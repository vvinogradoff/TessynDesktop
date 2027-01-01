using Tessyn.Web.Accounts;

namespace Tessyn.Web.Models;

/// <summary>One account as the administrator sees it: no secrets and no hashes.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record AdminAccount(
	string Id,
	string Email,
	string Name,
	AccountStatus Status,
	bool IsAdmin,
	DateTimeOffset CreatedUtc,
	DateTimeOffset? ConfirmedUtc,
	DateTimeOffset? DecidedUtc,
	DateTimeOffset? LastSignInUtc,
	bool HasLinkToken,
	bool DesktopOnline);
