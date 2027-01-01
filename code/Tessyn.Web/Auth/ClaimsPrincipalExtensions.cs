using System.Security.Claims;

namespace Tessyn.Web.Auth;

/// <remarks>Created by Claude</remarks>
public static class ClaimsPrincipalExtensions
{
	/// <summary>The id of the signed-in account; null for an anonymous caller.</summary>
	public static string? AccountId(this ClaimsPrincipal principal)
	{
		return principal.FindFirstValue(ClaimTypes.NameIdentifier);
	}
}
