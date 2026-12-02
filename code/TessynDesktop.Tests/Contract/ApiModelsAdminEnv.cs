using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.Contract;

/// <summary>
/// FR.34.5 over the real dispatcher: the real settings service on a temp data root, the real DPAPI key store (a temp file), the real registry and
/// <see cref="ApiModelsRpcModule"/>, plus a <see cref="ClientRpcModule"/> for the capability. The tester is scripted. Disposing deletes the temp directory.
/// </summary>
/// <remarks>Created by Claude</remarks>
internal sealed class ApiModelsAdminEnv : IDisposable
{
	/// <summary>A fake key value: it must never appear in a result, an event or an error.</summary>
	public const string KeyValue = "sk-test-0123456789abcdefghijklmnop";

	private readonly string _dir;
	private readonly List<(string Method, string Json)> _published = [];

	public AppSettingsService Settings { get; }
	public ApiKeyStore Keys { get; }
	public ApiModelRegistry Registry { get; }
	public RemoteEventBus Bus { get; } = new();
	public DaemonRunInfo RunInfo { get; } = new();
	public ScriptedApiModelTester Tester { get; } = new();
	public TdcpDispatcher Dispatcher { get; }
	public string DataRoot => _dir;
	public string KeyFile => Path.Combine(_dir, Constants.ApiModels.KeyFileName);

	/// <summary>The notifications published so far, as method and payload JSON.</summary>
	public IReadOnlyList<(string Method, string Json)> Published
	{
		get { lock (_published) return [.. _published]; }
	}

	public static readonly string[] MethodNames =
	[
		"apiKeys.list", "apiKeys.set", "apiKeys.delete", "apiModels.list", "apiModels.save", "apiModels.delete", "apiModels.test",
	];

	public ApiModelsAdminEnv(bool withTester = true)
	{
		_dir = Path.Combine(Path.GetTempPath(), "am-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(_dir);

		Settings = new AppSettingsService(_dir);
		Keys     = new ApiKeyStore(KeyFile);
		Registry = new ApiModelRegistry(Settings, Keys);
		Bus.Published += n =>
		{
			lock (_published)
				_published.Add((n.Method, n.Params.ToJsonString()));
		};

		Dispatcher = new TdcpDispatcher(
		[
			new ClientRpcModule(runInfo: RunInfo, eventLog: new EventLog(Bus), apiModels: Registry),
			new ApiModelsRpcModule(Keys, Registry, Bus, withTester ? Tester : null),
		]);
	}

	/// <summary>A valid definition; the tier is set.</summary>
	public static JsonObject Model(string name = "Flash", string key = "or-key", int? tier = 1, string url = "https://openrouter.ai/api/v1") => new()
	{
		["displayName"] = name, ["endpointUrl"] = url, ["modelName"] = "deepseek/flash", ["apiKeyName"] = key, ["type"] = "openAI",
		["tier"] = tier, ["supportsReasoning"] = true,
	};

	public async Task<JsonNode> CallAsync(string method, JsonNode? @params = null, TdcpTransport transport = TdcpTransport.Loopback)
	{
		var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method };
		if (@params != null)
			request["params"] = @params.DeepClone();
		return (await Dispatcher.HandleTextAsync(request.ToJsonString(), transport, CancellationToken.None))!;
	}

	/// <summary>The result of a call that must succeed.</summary>
	public async Task<JsonNode> ResultAsync(string method, JsonNode? @params = null)
	{
		var response = await CallAsync(method, @params);
		if (response["error"] != null)
			throw new InvalidOperationException(method + " failed: " + response["error"]!.ToJsonString());
		return response["result"]!;
	}

	public void Dispose()
	{
		Bus.Dispose();
		if (Directory.Exists(_dir))
			Directory.Delete(_dir, recursive: true);
	}
}

/// <summary>An <see cref="IApiModelTester"/> that answers a scripted result and records what it was given.</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class ScriptedApiModelTester : IApiModelTester
{
	public ApiModelTestResult Result { get; set; } = new(ApiModelTestOutcome.CallsTools, "Both requests worked.", TimeSpan.FromMilliseconds(1234));
	public List<ApiModelDefinition> Tested { get; } = [];

	public Task<ApiModelTestResult> TestAsync(ApiModelDefinition model, CancellationToken cancellationToken)
	{
		Tested.Add(model);
		return Task.FromResult(Result);
	}
}

