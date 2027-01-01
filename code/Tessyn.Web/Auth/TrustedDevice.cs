using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Tessyn.Web.Accounts;

namespace Tessyn.Web.Auth;

/// <summary>"Trusted device" cookie, issued on every successful login; lets a browser its owner has signed in with skip the limits that an attacker elsewhere can use up.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TrustedDevice
{
	private const int PayloadParts = 4;

	private readonly IDataProtector _protector;
	private readonly AuthSessionService _session;
	private readonly TimeProvider _time;

	public TrustedDevice(IDataProtectionProvider provider, AuthSessionService session, TimeProvider time)
	{
		_protector = provider.CreateProtector(Constants.Auth.DeviceProtectorPurpose);
		_session = session;
		_time = time;
	}

	/// <summary>True when this browser has signed in to this very account before, with its current password.</summary>
	public bool IsTrusted(HttpRequest request, Account? account)
	{
		if (account is null || !request.Cookies.TryGetValue(Constants.Auth.DeviceCookieName, out var cookie) || string.IsNullOrEmpty(cookie))
			return false;

		try
		{
			var parts = _protector.Unprotect(cookie).Split(Constants.Auth.DevicePayloadSeparator);
			if (parts.Length != PayloadParts || parts[0] != Constants.Auth.DevicePayloadVersion || parts[1] != account.Id)
				return false;

			if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(parts[2]), Encoding.UTF8.GetBytes(_session.PasswordStamp(account))))
				return false;

			return long.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var expiry)
				&& _time.GetUtcNow().ToUnixTimeSeconds() < expiry;
		}
		catch (CryptographicException)
		{
			return false;
		}
	}

	public void Issue(HttpResponse response, Account account)
	{
		var expires = _time.GetUtcNow().AddDays(Constants.Auth.DeviceCookieDays);
		var payload = string.Join(
			Constants.Auth.DevicePayloadSeparator,
			Constants.Auth.DevicePayloadVersion,
			account.Id,
			_session.PasswordStamp(account),
			expires.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
		response.Cookies.Append(Constants.Auth.DeviceCookieName, _protector.Protect(payload), new CookieOptions
		{
			HttpOnly = true,
			Secure = true,
			SameSite = SameSiteMode.Strict,
			Path = "/",
			Expires = expires,
			IsEssential = true,
		});
	}
}
