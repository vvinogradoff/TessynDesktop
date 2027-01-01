namespace Tessyn.Web.Options;

/// <remarks>Created by Claude</remarks>
public sealed class AuthOptions
{
	/// <summary>Login of the administrator's account. Read only on the very first start, before there is an accounts file.</summary>
	public string Email { get; set; } = string.Empty;

	/// <inheritdoc cref="Email"/>
	public string PasswordHash { get; set; } = string.Empty;

	/// <summary>Sliding idle timeout of the login cookie, in days.</summary>
	public int CookieDays { get; set; } = Constants.Defaults.CookieDays;

	/// <summary>Absolute lifetime of a login, in days, regardless of activity.</summary>
	public int AbsoluteDays { get; set; } = Constants.Defaults.AbsoluteDays;

	public ThrottleOptions Throttle { get; set; } = new();
}
