using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.Models;
using Tessyn.Web.Options;

namespace Tessyn.Web.Endpoints;

/// <summary>login / logout / me (contract section 7).</summary>
/// <remarks>Created by Claude</remarks>
public static class AuthEndpoints
{
	public static void MapAuthEndpoints(this IEndpointRouteBuilder routes)
	{
		routes.MapPost(Constants.Paths.Login, (Delegate)LoginAsync);
		routes.MapPost(Constants.Paths.Logout, (Delegate)LogoutAsync);
		routes.MapGet(Constants.Paths.Me, Me).RequireAuthorization();
	}

	private static async Task<IResult> LoginAsync(
		HttpContext context,
		LoginRequest? request,
		IOptions<TessynWebOptions> options,
		AccountStore accounts,
		PasswordHasher hasher,
		LoginThrottle throttle,
		AuthSessionService session,
		TrustedDevice device,
		TimeProvider time,
		ILoggerFactory loggerFactory)
	{
		var logger = loggerFactory.CreateLogger(Constants.Config.ServiceName + ".Auth");
		var ip = context.Connection.RemoteIpAddress?.ToString() ?? Constants.Auth.UnknownClientIp;
		var email = EmailAddress.TryParse(request?.Email);
		var account = email is null ? null : accounts.FindByEmail(email);

		// The attempt is recorded BEFORE the (slow) password check so parallel guesses all count; success removes it again.
		var decision = throttle.Begin(ip, device.IsTrusted(context.Request, account));
		if (decision.RetryAfter is { } retryAfter)
		{
			logger.LogWarning("Login throttled for {Ip}", ip);
			context.Response.Headers[Constants.Auth.RetryAfterHeader] = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
			return Results.Json(new ErrorResponse(Constants.Auth.ThrottledMessage, Constants.ErrorCodes.Throttled), statusCode: StatusCodes.Status429TooManyRequests);
		}

		var password = request?.Password ?? string.Empty;
		var withinLimits = password.Length <= Constants.Limits.MaxPasswordLength;

		// Always verify a password so an unknown email costs the same as a wrong password.
		var passwordOk = hasher.Verify(withinLimits ? password : string.Empty, account?.PasswordHash ?? Constants.Pbkdf2.DecoyHash);
		if (!passwordOk || !withinLimits || account?.PasswordHash is null)
		{
			logger.LogWarning("Failed login from {Ip}", ip);
			return Results.Json(new ErrorResponse(Constants.Auth.InvalidCredentialsMessage, Constants.ErrorCodes.InvalidCredentials), statusCode: StatusCodes.Status401Unauthorized);
		}

		throttle.Succeed(decision.Attempt!);

		// Only someone who knows the password learns where the account stands, and a refusal looks like "still waiting" (FR.37.06).
		if (account.Status != AccountStatus.Approved)
			return account.Status == AccountStatus.Suspended
				? Results.Json(new ErrorResponse(Constants.Auth.SuspendedMessage, Constants.ErrorCodes.Suspended), statusCode: StatusCodes.Status403Forbidden)
				: Results.Json(new ErrorResponse(Constants.Auth.NotApprovedMessage, Constants.ErrorCodes.NotApproved), statusCode: StatusCodes.Status403Forbidden);

		var now = time.GetUtcNow();
		account = accounts.Update(account.Id, a => a with { LastSignInUtc = now }) ?? account;
		var properties = new AuthenticationProperties
		{
			IsPersistent = true,
			AllowRefresh = true,
			ExpiresUtc = now.AddDays(options.Value.Auth.CookieDays),
		};
		await context.SignInAsync(Constants.Auth.CookieScheme, session.CreatePrincipal(account), properties);
		device.Issue(context.Response, account);
		return Results.Json(new AccountResponse(account));
	}

	private static async Task<IResult> LogoutAsync(HttpContext context, AuthSessionService session)
	{
		// Only an authenticated caller may revoke: it signs the account out on every device (and no other account).
		if (context.User.AccountId() is { } accountId)
			session.SignOutEverywhere(accountId);

		await context.SignOutAsync(Constants.Auth.CookieScheme);
		return Results.NoContent();
	}

	private static IResult Me(HttpContext context, AccountStore accounts)
	{
		return accounts.Find(context.User.AccountId()) is { } account
			? Results.Json(new AccountResponse(account))
			: Results.Unauthorized();
	}
}
