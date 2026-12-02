using System;
using System.Collections.Generic;

namespace TessynDesktop.Services.ApiModels;

/// <summary>The header allow/strip lists of pass-through (FR.34.15).</summary>
/// <remarks>Created by Claude</remarks>
public static class GatewayHeaderFilter
{
	/// <summary>Request headers never forwarded: the client's authentication, framing and hop-by-hop headers.</summary>
	private static readonly HashSet<string> _blockedRequest = new(StringComparer.OrdinalIgnoreCase)
	{
		"Authorization", "x-api-key", "Host", "Content-Length", "Origin",
		"Connection", "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization", "Proxy-Connection",
		"TE", "Trailer", "Transfer-Encoding", "Upgrade", "Expect", "Accept-Encoding", "Cookie",
	};

	/// <summary>Response headers never sent back: cookies, the decoded encoding and framing.</summary>
	private static readonly HashSet<string> _blockedResponse = new(StringComparer.OrdinalIgnoreCase)
	{
		"Set-Cookie", "Content-Encoding", "Content-Length", "Transfer-Encoding", "Connection", "Keep-Alive",
		"Proxy-Authenticate", "Proxy-Authorization", "TE", "Trailer", "Upgrade", "Date", "Server",
	};

	public static bool ForwardRequestHeader(string name) => !_blockedRequest.Contains(name);

	public static bool ForwardResponseHeader(string name) => !_blockedResponse.Contains(name);
}
