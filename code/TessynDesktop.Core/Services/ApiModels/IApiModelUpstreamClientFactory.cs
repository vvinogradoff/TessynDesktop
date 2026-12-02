using System.Net.Http;

namespace TessynDesktop.Services.ApiModels;

/// <summary>Creates the outbound HTTP client of the gateway (FR.34.14, FR.34.27). Tests replace it to reach the fake upstreams.</summary>
/// <remarks>Created by Claude</remarks>
public interface IApiModelUpstreamClientFactory
{
	/// <summary>A client with an infinite <c>Timeout</c> (the gateway enforces the idle timeout itself). The caller does not dispose it.</summary>
	/// <param name="httpsProxy">AppSettings.HttpsProxy; empty means direct.</param>
	HttpClient GetClient(string? httpsProxy);
}
