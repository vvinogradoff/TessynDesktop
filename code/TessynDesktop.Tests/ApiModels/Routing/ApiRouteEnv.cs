using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Routing;

/// <summary>A listener that only reports a port (0 = not listening), for the route resolver and the launcher.</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class PortListener : IAgentMcpServer
{
	public int Port { get; set; } = 48123;
	public void Start() { }
	public void Stop() { }
	public Task<string?> EnsureConfigFileAsync(string nodeId, string agentToken) => Task.FromResult<string?>(null);
	public Task<string?> EnsureConfigFileAsync(string nodeId, string agentToken, bool includeCmx, IReadOnlyList<string> externalServerIds) =>
		Task.FromResult<string?>(null);
}

/// <summary>
/// Real settings, key store, registry and token registry over a temp folder, with one API model <c>api:deepseek-v4-flash</c> whose key
/// <c>sk-test-0123456789</c> is stored (FR.34.27: test keys are fake).
/// </summary>
/// <remarks>Created by Claude</remarks>
internal sealed class ApiRouteEnv : IDisposable
{
	public const string ModelId = "api:deepseek-v4-flash";
	public const string KeyName = "openrouter";
	public const string KeyValue = "sk-test-0123456789";

	public string Root { get; } = Path.Combine(Path.GetTempPath(), "apiroute-" + Guid.NewGuid().ToString("N"));
	public AppSettingsService Settings { get; }
	public ApiKeyStore Keys { get; }
	public ApiModelRegistry Registry { get; }
	public ApiGatewayTokenRegistry Tokens { get; } = new();
	public PortListener Listener { get; } = new();
	public ModelRouteResolver Resolver { get; }
	public ApiModelDefinition Model { get; }

	public ApiRouteEnv(Func<IClaudeModelService?>? models = null)
	{
		Directory.CreateDirectory(Root);
		Settings = new AppSettingsService(Root);
		Settings.Settings.OllamaBaseUrl = "http://ollama.local:11434";
		Keys = new ApiKeyStore(Path.Combine(Root, "api-keys.dat"));
		Registry = new ApiModelRegistry(Settings, Keys);
		Keys.Save(KeyName, KeyValue);
		Model = Registry.Save(new ApiModelDefinition
		{
			DisplayName = "DeepSeek V4 Flash",
			EndpointUrl = "https://openrouter.ai/api/v1",
			ModelName = "deepseek/deepseek-v4.1-flash",
			ApiKeyName = KeyName,
			Type = ApiModelType.OpenAI,
			Tier = 1,
			ContextWindow = 1_000_000,
			MaxOutputTokens = 32_000,
		});
		Resolver = new ModelRouteResolver(Settings, models?.Invoke(), Registry, new Lazy<IAgentMcpServer>(() => Listener));
	}

	public ClaudeProcessLauncher NewLauncher() => new(Settings, Tokens, new Lazy<IAgentMcpServer>(() => Listener));

	public void Dispose()
	{
		// ISSUE.017: the fake's processes can hold files in the folder for a moment after the kill; retry the delete under a deadline.
		for (var attempt = 0; attempt < 40; attempt++)
		{
			try { Directory.Delete(Root, recursive: true); return; }
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
			Thread.Sleep(250);
		}
	}
}
