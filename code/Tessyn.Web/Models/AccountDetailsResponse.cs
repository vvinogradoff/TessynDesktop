namespace Tessyn.Web.Models;

/// <summary>The account page of the signed-in person.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record AccountDetailsResponse(
	string Email,
	string Name,
	bool IsAdmin,
	DateTimeOffset CreatedUtc,
	bool HasLinkToken,
	DateTimeOffset? LinkTokenCreatedUtc,
	bool DesktopOnline);
