using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;

namespace Tessyn.Web.Endpoints;

/// <summary>403 for a signed-in account that is not an administrator. The store is asked on every request, never the cookie.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AdministratorFilter : IEndpointFilter
{
	public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
	{
		var http = context.HttpContext;
		var accounts = http.RequestServices.GetRequiredService<AccountStore>();
		return accounts.Find(http.User.AccountId()) is { IsAdmin: true }
			? await next(context)
			: Results.StatusCode(StatusCodes.Status403Forbidden);
	}
}
