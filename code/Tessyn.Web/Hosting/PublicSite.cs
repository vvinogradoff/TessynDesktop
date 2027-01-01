using Microsoft.Extensions.Options;
using Tessyn.Web.Options;

namespace Tessyn.Web.Hosting;

/// <summary>Where people reach the site, and whether mails with links to it can be sent.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class PublicSite
{
	private readonly SmtpOptions _smtp;

	public PublicSite(IOptions<TessynWebOptions> options)
	{
		_smtp = options.Value.Smtp;
		BaseUrl = TryNormalize(options.Value.Registration.PublicBaseUrl);
	}

	/// <summary>The configured address without a trailing slash; null when there is no usable one.</summary>
	public string? BaseUrl { get; }

	public bool CanSendMail => BaseUrl is not null && IsMailConfigured(_smtp) && !IsImplicitTls(_smtp);

	/// <summary>The configured address; without one, the address the request came to.</summary>
	public string UrlFor(HttpRequest request)
	{
		return BaseUrl ?? $"{Uri.UriSchemeHttps}://{request.Host}";
	}

	/// <summary>An absolute https address without a path (http only for this computer), or null.</summary>
	public static string? TryNormalize(string? text)
	{
		if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var uri))
			return null;

		var secure = uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);
		if (!secure || uri.AbsolutePath != "/" || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.UserInfo.Length > 0)
			return null;

		return uri.GetLeftPart(UriPartial.Authority);
	}

	public static bool IsMailConfigured(SmtpOptions smtp)
	{
		return !string.IsNullOrWhiteSpace(smtp.PickupDirectory)
			|| (!string.IsNullOrWhiteSpace(smtp.Host) && !string.IsNullOrWhiteSpace(smtp.From));
	}

	/// <summary>True for a server port this client cannot talk to.</summary>
	public static bool IsImplicitTls(SmtpOptions smtp)
	{
		return string.IsNullOrWhiteSpace(smtp.PickupDirectory) && smtp.Port == Constants.Mail.ImplicitTlsPort;
	}
}
