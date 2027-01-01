using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.Models;
using Tessyn.Web.Options;

namespace Tessyn.Web.Endpoints;

/// <summary>login / logout / me, and the signed-out requests: register, forgot and set-password.</summary>
/// <remarks>Created by Claude</remarks>
public static class AuthEndpoints
{
	private const string MailRequestKeyPrefix = "mail-request:";
	private const string MailRequestDayKeyPrefix = "mail-request-day:";
	private const string SetPasswordKeyPrefix = "set-password:";
	private const string RegistrationBudgetKey = "registration-mails";

	public static void MapAuthEndpoints(this IEndpointRouteBuilder routes)
	{
		routes.MapPost(Constants.Paths.Login, (Delegate)LoginAsync);
		routes.MapPost(Constants.Paths.Logout, (Delegate)LogoutAsync);
		routes.MapGet(Constants.Paths.Me, Me).RequireAuthorization();
		routes.MapPost(Constants.Paths.Register, (Delegate)Register);
		routes.MapPost(Constants.Paths.Forgot, (Delegate)Forgot);
		routes.MapPost(Constants.Paths.SetPassword, (Delegate)SetPasswordAsync);
	}

	private static async Task<IResult> LoginAsync(
		HttpContext context,
		LoginRequest? request,
		IOptions<TessynWebOptions> options,
		AccountStore accounts,
		PasswordHasher hasher,
		PasswordGate gate,
		LoginThrottle throttle,
		AuthSessionService session,
		TrustedDevice device,
		TimeProvider time,
		ILoggerFactory loggerFactory)
	{
		var logger = loggerFactory.CreateLogger(Constants.Config.ServiceName + ".Auth");
		var ip = ClientIp(context);
		var email = EmailAddress.TryParse(request?.Email);
		var account = email is null ? null : accounts.FindByEmail(email);

		// The attempt is recorded BEFORE the (slow) password check so parallel guesses all count; success removes it again.
		var decision = throttle.Begin(ip, email?.Key, device.IsTrusted(context.Request, account));
		if (decision.RetryAfter is { } retryAfter)
		{
			logger.LogWarning("Login throttled for {Ip}", ip);
			return ErrorResults.Throttled(context.Response, retryAfter, Constants.Auth.ThrottledMessage);
		}

		var password = request?.Password ?? string.Empty;
		var withinLimits = password.Length <= Constants.Limits.MaxPasswordLength;
		bool passwordOk;
		using (var slot = await gate.TryEnterAsync(context.RequestAborted))
		{
			if (slot is null)
			{
				throttle.Cancel(decision.Attempt!);
				return Busy(context.Response);
			}

			// Always verify a password so an unknown email costs the same as a wrong password.
			passwordOk = hasher.Verify(withinLimits ? password : string.Empty, account?.PasswordHash ?? Constants.Pbkdf2.DecoyHash);
		}

		if (!passwordOk || !withinLimits || account?.PasswordHash is null)
		{
			logger.LogWarning("Failed login from {Ip}", ip);
			return InvalidCredentials();
		}

		throttle.Succeed(decision.Attempt!);

		// Only someone who knows the password learns where the account stands, and a refusal looks like "still waiting" (FR.38.06).
		if (account.Status != AccountStatus.Approved)
			return account.Status == AccountStatus.Suspended
				? ErrorResults.Error(StatusCodes.Status403Forbidden, Constants.Auth.SuspendedMessage, Constants.ErrorCodes.Suspended)
				: ErrorResults.Error(StatusCodes.Status403Forbidden, Constants.Auth.NotApprovedMessage, Constants.ErrorCodes.NotApproved);

		if (session.RecordSignIn(account) is not { } signedIn)
			return InvalidCredentials();

		var properties = new AuthenticationProperties
		{
			IsPersistent = true,
			AllowRefresh = true,
			ExpiresUtc = time.GetUtcNow().AddDays(options.Value.Auth.CookieDays),
		};
		await context.SignInAsync(Constants.Auth.CookieScheme, session.CreatePrincipal(signedIn), properties);
		device.Issue(context.Response, signedIn);
		return Results.Json(new AccountResponse(signedIn));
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

	// Register and Forgot must never look an address up: the answer and its timing would tell who has an account.
	private static IResult Register(
		HttpContext context,
		RegisterRequest? request,
		IOptions<TessynWebOptions> options,
		SlidingWindowLimiter limiter,
		AccountJobQueue jobs)
	{
		var registration = options.Value.Registration;
		if (!registration.Enabled)
			return ErrorResults.Error(StatusCodes.Status403Forbidden, Constants.Auth.RegistrationClosedMessage, Constants.ErrorCodes.RegistrationClosed);

		if (EmailAddress.TryParse(request?.Email) is not { } email)
			return InvalidEmail();

		var name = request!.Name?.Trim() ?? string.Empty;
		if (!IsValidName(name))
			return ErrorResults.Error(StatusCodes.Status400BadRequest, Constants.Auth.InvalidNameMessage, Constants.ErrorCodes.InvalidName);

		if (ThrottleMailRequest(context, limiter, options.Value) is { } throttled)
			return throttled;

		var window = TimeSpan.FromHours(Constants.Limits.MailBudgetHours);
		if (!limiter.TryTake(RegistrationBudgetKey, registration.RegistrationMailsPerDay, window, out _))
			return Unavailable();

		if (jobs.TryEnqueue(new AccountJob(AccountJobKind.Register, email, name)))
			return Sent();

		limiter.Return(RegistrationBudgetKey);
		return Unavailable();
	}

	private static IResult Forgot(
		HttpContext context,
		ForgotRequest? request,
		IOptions<TessynWebOptions> options,
		SlidingWindowLimiter limiter,
		AccountJobQueue jobs)
	{
		if (EmailAddress.TryParse(request?.Email) is not { } email)
			return InvalidEmail();

		if (ThrottleMailRequest(context, limiter, options.Value) is { } throttled)
			return throttled;

		return jobs.TryEnqueue(new AccountJob(AccountJobKind.Forgot, email)) ? Sent() : Unavailable();
	}

	private static async Task<IResult> SetPasswordAsync(
		HttpContext context,
		SetPasswordRequest? request,
		IOptions<TessynWebOptions> options,
		SlidingWindowLimiter limiter,
		PasswordSetter setter,
		LoginThrottle loginThrottle,
		TrustedDevice device)
	{
		var throttle = options.Value.Auth.Throttle;
		var ip = ClientIp(context);
		var key = SetPasswordKeyPrefix + LoginThrottle.KeyFor(ip);
		if (!limiter.TryTake(key, throttle.SetPasswordPerIp, TimeSpan.FromMinutes(throttle.SetPasswordWindowMinutes), out var retryAfter))
			return ErrorResults.Throttled(context.Response, retryAfter, Constants.Auth.TooManyAttemptsMessage);

		var result = await setter.SetAsync(request?.Token ?? string.Empty, request?.Password ?? string.Empty, context.RequestAborted);
		if (result.Account is { } account)
		{
			// Whoever can open the mailed link owns the address. This is their way back in while somebody else uses up its sign-in limits.
			loginThrottle.Forgive(ip, EmailAddress.KeyOf(account.Email));
			device.Issue(context.Response, account);
		}

		return result.Outcome switch
		{
			SetPasswordOutcome.Approved => Results.Json(new StatusResponse(Constants.Auth.ApprovedStatus)),
			SetPasswordOutcome.Pending => Results.Json(new StatusResponse(Constants.Auth.PendingStatus)),
			SetPasswordOutcome.WeakPassword => ErrorResults.Error(StatusCodes.Status400BadRequest, Constants.Auth.WeakPasswordMessage, Constants.ErrorCodes.WeakPassword),
			SetPasswordOutcome.Busy => Busy(context.Response),
			_ => ErrorResults.Error(StatusCodes.Status410Gone, Constants.Auth.LinkExpiredMessage, Constants.ErrorCodes.LinkExpired),
		};
	}

	private static string ClientIp(HttpContext context)
	{
		return context.Connection.RemoteIpAddress?.ToString() ?? Constants.Auth.UnknownClientIp;
	}

	/// <summary>Null when this IP may still ask for a mail.</summary>
	private static IResult? ThrottleMailRequest(HttpContext context, SlidingWindowLimiter limiter, TessynWebOptions options)
	{
		var throttle = options.Auth.Throttle;
		var ipKey = LoginThrottle.KeyFor(ClientIp(context));
		var allowed = limiter.TryTake(MailRequestKeyPrefix + ipKey, throttle.MailRequestsPerIp, TimeSpan.FromMinutes(throttle.MailRequestWindowMinutes), out var retryAfter)
			&& limiter.TryTake(MailRequestDayKeyPrefix + ipKey, throttle.MailRequestsPerIpPerDay, TimeSpan.FromDays(1), out retryAfter);
		return allowed ? null : ErrorResults.Throttled(context.Response, retryAfter, Constants.Auth.TooManyAttemptsMessage);
	}

	/// <summary>1 to 80 characters that can be shown on one line.</summary>
	private static bool IsValidName(string name)
	{
		return name.Length is > 0 and <= Constants.Accounts.MaxNameLength
			&& !name.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029');
	}

	private static IResult InvalidCredentials()
	{
		return ErrorResults.Error(StatusCodes.Status401Unauthorized, Constants.Auth.InvalidCredentialsMessage, Constants.ErrorCodes.InvalidCredentials);
	}

	private static IResult Sent()
	{
		return Results.Json(new StatusResponse(Constants.Auth.SentStatus), statusCode: StatusCodes.Status202Accepted);
	}

	private static IResult InvalidEmail()
	{
		return ErrorResults.Error(StatusCodes.Status400BadRequest, Constants.Auth.InvalidEmailMessage, Constants.ErrorCodes.InvalidEmail);
	}

	private static IResult Unavailable()
	{
		return ErrorResults.Error(StatusCodes.Status503ServiceUnavailable, Constants.Auth.BusyMessage, Constants.ErrorCodes.Busy);
	}

	/// <summary>No password hashing slot became free in time.</summary>
	private static IResult Busy(HttpResponse response)
	{
		return ErrorResults.Throttled(response, TimeSpan.FromSeconds(Constants.Limits.BusyPasswordRetrySeconds), Constants.Auth.TooManyAttemptsMessage);
	}
}
