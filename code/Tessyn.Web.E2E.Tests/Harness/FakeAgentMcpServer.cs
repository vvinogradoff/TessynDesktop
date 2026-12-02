using TessynDesktop.Services;

namespace Tessyn.Web.E2E.Tests.Harness;

/// <summary>No in-process MCP server: turns get no MCP config.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class FakeAgentMcpServer : IAgentMcpServer
{
	/// <summary>A listener port like a started daemon has (FR.34.14: an API turn is refused without one). Set 0 to simulate a down listener.</summary>
	public int Port { get; set; } = 54321;

	public void Start()
	{
	}

	public void Stop()
	{
	}

	public Task<string?> EnsureConfigFileAsync(string nodeId, string agentToken) => Task.FromResult<string?>(null);

	public Task<string?> EnsureConfigFileAsync(string nodeId, string agentToken, bool includeCmx, IReadOnlyList<string> externalServerIds) => Task.FromResult<string?>(null);
}
