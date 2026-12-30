using Microsoft.Extensions.Options;
using Tessyn.Web.Options;

namespace Tessyn.Web.Push;

/// <summary>
/// Which notification addresses are accepted. The server posts to whatever a subscription names, so anything but an https address
/// at a known push service would let a stranger make the server send requests anywhere.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class PushEndpointPolicy
{
	private readonly IReadOnlyList<string> _hosts;

	public PushEndpointPolicy(IOptions<TessynWebOptions> options)
	{
		var configured = options.Value.Push.AllowedHosts;
		_hosts = configured.Length > 0 ? configured : Constants.Push.AllowedHosts;
	}

	public bool IsAllowed(string? endpoint)
	{
		if (string.IsNullOrWhiteSpace(endpoint) || endpoint.Length > Constants.Push.MaxEndpointLength)
			return false;

		if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
			|| uri.Scheme != Uri.UriSchemeHttps
			|| !uri.IsDefaultPort
			|| uri.UserInfo.Length > 0
			|| uri.HostNameType != UriHostNameType.Dns)
			return false;

		return _hosts.Any(pattern => Matches(uri.IdnHost, pattern));
	}

	/// <summary>A <c>*.</c> pattern takes any name under the domain; the dot stays in the comparison, so only whole labels match.</summary>
	private static bool Matches(string host, string pattern)
	{
		return pattern.StartsWith(Constants.Push.AnySubdomainPrefix, StringComparison.Ordinal)
			? host.EndsWith(pattern[1..], StringComparison.OrdinalIgnoreCase) && host.Length > pattern.Length - 1
			: host.Equals(pattern, StringComparison.OrdinalIgnoreCase);
	}
}
