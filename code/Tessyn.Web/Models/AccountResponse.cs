using System.Text.Json.Serialization;
using Tessyn.Web.Accounts;

namespace Tessyn.Web.Models;

/// <summary>The signed-in account, as the browser needs it to decide what to show.</summary>
/// <remarks>Created by Claude</remarks>
[method: JsonConstructor]
public sealed record AccountResponse(string Email, string Name, bool IsAdmin, bool HasLinkToken)
{
	public AccountResponse(Account account) : this(account.Email, account.Name, account.IsAdmin, account.LinkTokenSha256 is not null)
	{
	}
}
