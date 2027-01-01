using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.Hosting;
using Tessyn.Web.Models;

namespace Tessyn.Web.Endpoints;

/// <summary>The signed-in person's own account: what it is, a new link token, deleting it.</summary>
/// <remarks>Created by Claude</remarks>
public static class AccountEndpoints
{
	public static void MapAccountEndpoints(this IEndpointRouteBuilder routes)
	{
		routes.MapGet(Constants.Paths.Account, Details).RequireAuthorization();
		routes.MapPost(Constants.Paths.AccountLinkToken, (Delegate)NewLinkToken).RequireAuthorization();
		routes.MapPost(Constants.Paths.AccountDelete, (Delegate)DeleteAsync).RequireAuthorization();
	}

	private static IResult Details(ClaimsPrincipal user, AccountStore accounts, IAccountConnections connections)
	{
		if (accounts.Find(user.AccountId()) is not { } account)
			return Results.Unauthorized();

		return Results.Json(new AccountDetailsResponse(
			account.Email,
			account.Name,
			account.IsAdmin,
			account.CreatedUtc,
			account.LinkTokenSha256 is not null,
			account.LinkTokenCreatedUtc,
			connections.IsDesktopOnline(account.Id)));
	}

	private static IResult NewLinkToken(
		HttpContext context,
		AccountStore accounts,
		SecretTokens tokens,
		IAccountConnections connections,
		PublicSite site,
		TimeProvider time)
	{
		var token = tokens.Create();
		var created = time.GetUtcNow();
		var updated = accounts.Update(context.User.AccountId()!, a => a with { LinkTokenSha256 = tokens.HashOf(token), LinkTokenCreatedUtc = created });
		if (updated is null)
			return Results.Unauthorized();

		connections.DisconnectDesktop(updated.Id);
		return Results.Json(new LinkTokenResponse(token, site.UrlFor(context.Request), created));
	}

	private static async Task<IResult> DeleteAsync(
		HttpContext context,
		DeleteAccountRequest? request,
		AccountStore accounts,
		PasswordHasher hasher,
		PasswordGate gate,
		LoginThrottle throttle,
		TrustedDevice device,
		IAccountConnections connections,
		ILoggerFactory loggerFactory)
	{
		if (accounts.Find(context.User.AccountId()) is not { } account)
			return Results.Unauthorized();

		if (account.IsAdmin)
			return AdministratorsAccount();

		// A stolen sign-in must not be a way to try passwords without limits.
		var ip = context.Connection.RemoteIpAddress?.ToString() ?? Constants.Auth.UnknownClientIp;
		var decision = throttle.Begin(ip, EmailAddress.KeyOf(account.Email), device.IsTrusted(context.Request, account));
		if (decision.RetryAfter is { } retryAfter)
			return ErrorResults.Throttled(context.Response, retryAfter, Constants.Auth.ThrottledMessage);

		var password = request?.Password ?? string.Empty;
		bool passwordOk;
		using (var slot = await gate.TryEnterAsync(context.RequestAborted))
		{
			if (slot is null)
			{
				throttle.Cancel(decision.Attempt!);
				return ErrorResults.Throttled(context.Response, TimeSpan.FromSeconds(Constants.Limits.BusyPasswordRetrySeconds), Constants.Auth.TooManyAttemptsMessage);
			}

			passwordOk = password.Length <= Constants.Limits.MaxPasswordLength && hasher.Verify(password, account.PasswordHash ?? Constants.Pbkdf2.DecoyHash);
		}

		if (!passwordOk)
			return ErrorResults.Error(StatusCodes.Status401Unauthorized, Constants.Auth.InvalidCredentialsMessage, Constants.ErrorCodes.InvalidCredentials);

		throttle.Succeed(decision.Attempt!);
		if (!accounts.Remove(account.Id, a => !a.IsAdmin) && accounts.Find(account.Id) is not null)
			return AdministratorsAccount();

		connections.Forget(account.Id);
		loggerFactory.CreateLogger(Constants.Config.ServiceName + ".Auth").LogInformation("Account {AccountId} was deleted by its owner", account.Id);
		await context.SignOutAsync(Constants.Auth.CookieScheme);
		return Results.NoContent();
	}

	private static IResult AdministratorsAccount()
	{
		return ErrorResults.Error(StatusCodes.Status409Conflict, Constants.Auth.AdminAccountMessage, Constants.ErrorCodes.AdminAccount);
	}
}
