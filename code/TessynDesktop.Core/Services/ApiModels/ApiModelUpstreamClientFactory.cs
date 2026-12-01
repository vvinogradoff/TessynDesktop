using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Threading;

namespace TessynDesktop.Services.ApiModels;

/// <summary>The real outbound client: its own handler (not the shared singleton), the proxy setting, the connect timeout and decompression (FR.34.14, FR.34.15).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiModelUpstreamClientFactory : IApiModelUpstreamClientFactory
{
	private readonly ConcurrentDictionary<string, HttpClient> _clients = new(StringComparer.Ordinal);

	public HttpClient GetClient(string? httpsProxy)
	{
		var key = httpsProxy?.Trim() ?? string.Empty;
		return _clients.GetOrAdd(key, Create);
	}

	private static HttpClient Create(string proxy)
	{
		var handler = new SocketsHttpHandler
		{
			ConnectTimeout = Constants.ApiModels.ConnectTimeout,
			AutomaticDecompression = DecompressionMethods.All,
			UseCookies = false,
			AllowAutoRedirect = false,
			MaxResponseDrainSize = 0, // a cancelled request must close the provider connection at once, not drain it
			PooledConnectionLifetime = TimeSpan.FromMinutes(5),
			UseProxy = proxy.Length > 0,
		};
		if (proxy.Length > 0)
			handler.Proxy = new WebProxy(proxy);

		return new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
	}
}
