using System.Diagnostics;
using TessynDesktop.Tests.ApiModels.Gateway;
using TessynDesktop.Tests.ApiModels.Translation;

namespace TessynDesktop.WPF.E2E.Tests;

/// <summary>
/// End to end for a turn on an API model in the WPF client (TC.AM.80 harness, TC.AM.81, TC.AM.82; FR.34.1, FR.34.10, FR.34.14-FR.34.18): the BUILT app against
/// <see cref="ApiE2EDaemon"/>, whose turns run the real engine, route resolver and launcher over the fake <c>claude</c> in gateway mode. The fake calls
/// <c>ANTHROPIC_BASE_URL/v1/messages?beta=true</c> with its gateway token; the real gateway answers from the fake upstream A (Type Anthropic, pass-through) or B (Type OpenAI,
/// translated from a recorded stream). The model picker and the Send button are driven through UI Automation; the transcript is read from the session file.
/// <b>Explicitly-run project:</b> run it only through <c>tools\e2e\Run-WpfE2E.ps1</c> (NR.6).
/// </summary>
/// <remarks>Created by Claude</remarks>
[Collection("wpf-app-e2e")]
public sealed class WpfApiTurnE2ETests : IAsyncLifetime
{
	private const string AnswerA = "from upstream A";
	private const string UpstreamAnswer = """{"id":"msg_1","type":"message","role":"assistant","content":[{"type":"text","text":"from upstream A"}],"stop_reason":"end_turn","usage":{"input_tokens":7,"output_tokens":9}}""";

	private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
	private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);

	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-wpf-apiturn-e2e-" + Guid.NewGuid().ToString("N"));
	private readonly UiAutomationClicker _clicker = new();
	private readonly UiAutomationComboBox _combos = new();
	private ApiE2EDaemon _daemon = null!;
	private AppProcessHarness _app = null!;

	public Task InitializeAsync()
	{
		Directory.CreateDirectory(_root);
		_daemon = new ApiE2EDaemon();
		_daemon.UpstreamA.Script = ctx => ctx.JsonAsync(200, UpstreamAnswer);
		return Task.CompletedTask;
	}

	public Task DisposeAsync()
	{
		_daemon.Dispose();
		try
		{
			Directory.Delete(_root, recursive: true);
		}
		catch (IOException)
		{
			// WebView2 helper processes can hold the data folder for a moment; the folder is in %TEMP%.
		}

		return Task.CompletedTask;
	}

	private async Task<Process> StartAsync()
	{
		_app = new AppProcessHarness(_root, _daemon.WriteDiscovery(_root));
		var process = _app.Start();
		var started = await _app.WaitForLogAsync(process, StartTimeout, "Connected to daemon run", $"Session {_daemon.Session.NodeId} opened", "click-to-first-paint");
		Assert.True(started, "The app did not open the session. Log:\n" + _app.ReadLog());
		return process;
	}

	private async Task WaitForAsync(Func<bool> condition, string what)
	{
		var deadline = DateTime.UtcNow + StepTimeout;
		while (DateTime.UtcNow < deadline && !condition())
			await Task.Delay(100);

		Assert.True(condition(), $"Expected: {what}. Log:\n{_app.ReadLog()}");
	}

	private string Transcript() => SharedFile.ReadAllText(_daemon.Env.Base.Files.GetFullPath(_daemon.Session.FileName));

	private async Task SendOnModelAsync(Process process, string modelName, string prompt)
	{
		var picker = await _combos.ReadLinesAsync(process, "Model", StepTimeout);
		Assert.Contains(picker, l => l.Name == modelName);
		Assert.True(await _combos.SelectAsync(process, "Model", modelName, StepTimeout), $"{modelName} could not be picked. Log:\n" + _app.ReadLog());
		Assert.True(await _clicker.SetTextAsync(process, "Prompt input", prompt, StepTimeout), "The prompt input was not found. Log:\n" + _app.ReadLog());
		Assert.True(await _clicker.ClickAsync(process, "Send", StepTimeout), "The Send button was not found. Log:\n" + _app.ReadLog());
	}

	/// <summary>TC.AM.80 (the WPF harness): the daemon of these tests registers the API services, serves the API models in the catalog and gives the app a working listener.</summary>
	[Fact]
	public async Task TC_AM_80_TheWpfHarness_ServesTheApiModelsAndAListenerForTheGateway()
	{
		using var process = await StartAsync();
		try
		{
			Assert.True(_daemon.Server.Port > 0, "The gateway listener did not start.");
			var picker = await _combos.ReadLinesAsync(process, "Model", StepTimeout);
			Assert.Contains(picker, l => l.Name == ApiE2EDaemon.ModelAName);
			Assert.Contains(picker, l => l.Name == ApiE2EDaemon.ModelBName);
			Assert.DoesNotContain("[ERR]", _app.ReadLog());
		}
		finally
		{
			_app.Stop(process);
		}
	}

	/// <summary>TC.AM.81: S sends on "DeepSeek V4 Flash" (Type Anthropic); the fake CLI calls upstream A through the gateway; the answer is in the transcript, stamped with the model, and the status bar names it.</summary>
	[Fact]
	public async Task TC_AM_81_ATurnOnAnAnthropicTypeModel_GoesThroughTheGatewayToUpstreamA_AndShowsTheModelInTheStatusBar()
	{
		_daemon.Cli.GatewayMode = "call";
		using var process = await StartAsync();
		try
		{
			await SendOnModelAsync(process, ApiE2EDaemon.ModelAName, "hello via the gateway");

			await WaitForAsync(() => Transcript().Contains(AnswerA, StringComparison.Ordinal), "the upstream's answer written to the transcript");
			Assert.Contains(_daemon.ModelAId, Transcript());   // the answer is stamped with the model
			var token = Assert.Single(_daemon.Minted).Token;
			var seen = Assert.Single(_daemon.UpstreamA.Requests);
			Assert.Contains(ApiE2EDaemon.KeyValue, string.Concat(seen.Headers.Values));        // the provider key went to the provider...
			Assert.DoesNotContain(token, string.Concat(seen.Headers.Values));                   // ...the gateway token did not
			Assert.DoesNotContain(ApiE2EDaemon.KeyValue, Transcript());
			Assert.DoesNotContain(token, Transcript());
			await WaitForAsync(() => _clicker.TextExists(process, ApiE2EDaemon.ModelAName + "  ·  API"), "the status bar to show 'DeepSeek V4 Flash  ·  API'");
			Assert.DoesNotContain("[ERR]", _app.ReadLog());
		}
		finally
		{
			_app.Stop(process);
		}
	}

	/// <summary>TC.AM.82: on "GLM OA" (Type OpenAI) the fake CLI sends a streamed request with a tool; the gateway translates upstream B's recorded stream; the transcript shows the thinking text and the tool call.</summary>
	[Fact]
	public async Task TC_AM_82_ATurnOnAnOpenAiTypeModel_IsTranslated_AndTheTranscriptShowsTheThinkingAndTheToolCall()
	{
		_daemon.Cli.GatewayMode = "sse";
		var recorded = TranslationFixtures.OpenAi("C5a-reasoning-object-high.stream.response.sse").Replace("\r\n", "\n");
		_daemon.UpstreamB.Script = ctx => ctx.StreamAsync(recorded.Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(e => e + "\n\n"));
		using var process = await StartAsync();
		try
		{
			await SendOnModelAsync(process, ApiE2EDaemon.ModelBName, "what is the weather in Paris");

			await WaitForAsync(() => Transcript().Contains("[tool_use get_weather]", StringComparison.Ordinal), "the translated tool call in the transcript");
			Assert.Contains("thinking: The user asks", Transcript());
			var seen = Assert.Single(_daemon.UpstreamB.Requests);
			Assert.Equal("/v1/chat/completions", seen.PathAndQuery);
			Assert.Equal("Bearer " + ApiE2EDaemon.KeyValue, seen.Header("Authorization"));
			Assert.Equal("get_weather", (string)seen.BodyJson!["tools"]![0]!["function"]!["name"]!);
			await WaitForAsync(() => _clicker.TextExists(process, ApiE2EDaemon.ModelBName + "  ·  API"), "the status bar to show 'GLM OA  ·  API'");
			Assert.DoesNotContain("[ERR]", _app.ReadLog());
		}
		finally
		{
			_app.Stop(process);
		}
	}
}
