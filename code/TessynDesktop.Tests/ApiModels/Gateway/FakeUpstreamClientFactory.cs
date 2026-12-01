using System.Net;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Gateway;

/// <summary>
/// The tests' outbound client (FR.34.27): the model keeps its real-looking URL (<c>https://upstream-a.test/anthropic</c>) and this factory sends
/// the request to the fake upstream of that host on a loopback port, keeping path and query. Records every proxy value it was asked for.
/// </summary>
internal sealed class FakeUpstreamClientFactory : IApiModelUpstreamClientFactory
{
	public const string HostA = "upstream-a.test";
	public const string HostB = "upstream-b.test";

	private readonly Dictionary<string, int> _ports = new(StringComparer.OrdinalIgnoreCase);
	private readonly List<string> _proxies = [];

	public IReadOnlyList<string> ProxiesAsked
	{
		get { lock (_proxies) return _proxies.ToArray(); }
	}

	public void Route(string host, FakeUpstream upstream) => _ports[host] = upstream.Port;

	public void Route(string host, int port) => _ports[host] = port;

	public HttpClient GetClient(string? httpsProxy)
	{
		lock (_proxies)
			_proxies.Add(httpsProxy ?? string.Empty);
		var inner = new SocketsHttpHandler
		{
			AutomaticDecompression = DecompressionMethods.All,
			UseProxy = false,
			UseCookies = false,
			MaxResponseDrainSize = 0, // a cancelled request must close the provider connection at once, not drain it
		};
		return new HttpClient(new RedirectingHandler(inner, _ports), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
	}

	private sealed class RedirectingHandler : DelegatingHandler
	{
		private readonly Dictionary<string, int> _ports;

		public RedirectingHandler(HttpMessageHandler inner, Dictionary<string, int> ports) : base(inner)
		{
			_ports = ports;
		}

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var original = request.RequestUri!;
			if (_ports.TryGetValue(original.Host, out var port))
				request.RequestUri = new UriBuilder(original) { Scheme = "http", Host = "127.0.0.1", Port = port }.Uri;
			return base.SendAsync(request, cancellationToken);
		}
	}
}
