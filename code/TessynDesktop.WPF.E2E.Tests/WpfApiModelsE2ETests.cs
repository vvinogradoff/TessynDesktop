﻿using System.Diagnostics;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Tests.Client;
using TessynDesktop.Tests.Services;

namespace TessynDesktop.WPF.E2E.Tests;

/// <summary>
/// A test-only <c>catalog.get</c> over the real API model registry: Default and one entry per API model (provider <c>api</c>, engine <c>claude</c>), so the picker of the app shows
/// what Settings > API Models saved. The daemon's own catalog merge is the catalog worker's; this module stands in for it in the E2E.
/// </summary>
/// <remarks>Created by Claude</remarks>
internal sealed class ApiCatalogTestModule(IApiModelRegistry registry) : IRemoteRpcModule
{
	public void Register(TdcpMethodRegistry methods) =>
		methods.AddSync("catalog.get", _ => new CatalogResult(
			[new ModelOptionDto("default", "Default", null), .. registry.GetAll().Select(m => new ModelOptionDto(m.Id, m.DisplayName, ModelProvider.Api, "claude", m.SupportsReasoning ? [new ModelEffortDto("high"), new ModelEffortDto("low")] : []))],
			["default", "high"],
			[new ProfileOptionDto("default", "[Sys] Default")]), remoteCallable: true);
}

/// <summary>An <see cref="IRemoteEventBus"/> that hands every call to the bus of the host once the host exists (the dispatcher is built before the host).</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class ForwardingEventBus(Func<IRemoteEventBus> target) : IRemoteEventBus
{
	public event Action<RemoteNotification>? Published
	{
		add => target().Published += value;
		remove => target().Published -= value;
	}

	public void Publish(string method, object payload) => target().Publish(method, payload);

	public void PublishCoalesced(string method, string key, Func<object?> payloadFactory, TimeSpan window) => target().PublishCoalesced(method, key, payloadFactory, window);

	public void FlushPending(string method, string key) => target().FlushPending(method, key);
}

/// <summary>
/// End to end for Settings > API Models (TC.AM.23, TC.AM.24, FR.34.6, FR.34.7): the BUILT WPF app against a real loopback daemon whose <c>apiKeys.*</c> and <c>apiModels.*</c> are the real
/// <see cref="ApiModelsRpcModule"/> over the real registry and a real DPAPI key store in a temp folder. The key dialog is answered by the <c>--test-dialog</c> script
/// (<c>key:&lt;name&gt;=&lt;value&gt;</c>), so no window waits for typing; the key is fake (<c>sk-test-…</c>). Run only through <c>tools\e2e\Run-WpfE2E.ps1</c>.
/// </summary>
/// <remarks>Created by Claude</remarks>
[Collection("wpf-app-e2e")]
public sealed class WpfApiModelsE2ETests : IDisposable
{
	private const string KeyValue = "sk-test-1";
	private const string Create = "Create new…";

	private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
	private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);

	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-wpf-apimodels-e2e-" + Guid.NewGuid().ToString("N"));
	private readonly FocusRefsEnv _env = new();
	private readonly AppSettingsService _settings;
	private readonly ApiKeyStore _keys;
	private readonly ApiModelRegistry _registry;
	private readonly ClientTestHost _host;
	private readonly AppProcessHarness _app;
	private readonly UiAutomationClicker _clicker = new();
	private readonly UiAutomationComboBox _combos = new();
	private readonly UiAutomationExpander _expanders = new();
	private readonly ScriptedSettingsSections _sections = new();
	private readonly string _main;

	public WpfApiModelsE2ETests()
	{
		Directory.CreateDirectory(_root);
		_env.WriteBodies(Enumerable.Range(0, 4).Select(i => i % 2 == 0 ? $"question {i}" : $"answer {i}").ToArray());
		_main = _env.Session.NodeId;

		_settings = new AppSettingsService(_root);
		_keys = new ApiKeyStore(Path.Combine(_root, Constants.ApiModels.KeyFileName));
		_registry = new ApiModelRegistry(_settings, _keys);

		var activity = new ActivityByNodeService();
		var states = new SessionStateBuilder(_env.Base.Registry, TestEngines.Claude(new StubStreamingManager()), _env.Attention, activity);
		var tree = new TreeRemoteRpcModule(new RemoteTreeReader(_env.Base.Settings), _env.Base.Registry, states, activity, new TreeVersionTracker(),
			new FakeDirectoryLabelService(), new InProcFakeIndexService(), new FakeSessionSearchService());
		ClientTestHost? host = null;
		var bus = new ForwardingEventBus(() => host!.Bus);
		_host = host = new ClientTestHost((run, log) => new TdcpDispatcher(
		[
			new ClientRpcModule(runInfo: run, eventLog: log, settingsSections: _sections, apiModels: _registry),
			.. _env.Modules, tree, new SettingsRpcModule(_sections), new ToolbarTestModule(), new ApiCatalogTestModule(_registry),
			new ApiModelsRpcModule(_keys, _registry, bus),
		]));

		var tokens = new TdcpTokenStore(Path.Combine(_root, "tdcp-token.dat"));
		tokens.Save(ClientTestHost.Token);
		var daemonFile = Path.Combine(_root, "daemon.json");
		new DaemonDiscoveryFile(_host.RunInfo, tokens, daemonFile).Write(_host.Port);

		var clients = Directory.CreateDirectory(Path.Combine(_root, "clients"));
		File.WriteAllText(Path.Combine(clients.FullName, "wpf.json"),
			$"{{\"lastSelectedNodeId\":\"{_main}\",\"expandedNodeIds\":[\"{_env.Base.Directory.NodeId}\"]}}");
		_app = new AppProcessHarness(_root, daemonFile);
	}

	public void Dispose()
	{
		_host.Dispose();
		_env.Dispose();
		try
		{
			Directory.Delete(_root, recursive: true);
		}
		catch (IOException)
		{
			// WebView2 helper processes can hold the data folder for a moment; the folder is in %TEMP%.
		}
	}

	private static string[] Dialogs(params string[] answers) => answers.SelectMany(a => new[] { "--test-dialog", a }).ToArray();

	private async Task<Process> StartAsync(params string[] extraArguments)
	{
		var process = _app.Start(extraArguments);
		var ready = await _app.WaitForLogAsync(process, StartTimeout, "Connected to daemon run", $"Session {_main} opened");
		Assert.True(ready, "The app did not open the session. Log:\n" + _app.ReadLog());
		return process;
	}

	private async Task OpenApiModelsTabAsync(Process process)
	{
		Assert.True(await _clicker.ClickMainMenuItemAsync(process, "Settings…", StepTimeout), "The Settings entry of the main menu was not found. Log:\n" + _app.ReadLog());
		Assert.True(await _clicker.SelectTabAsync(process, "API Models tab", StepTimeout), "The API Models tab was not found. Log:\n" + _app.ReadLog());
		Assert.True(await _clicker.WaitForButtonAsync(process, "Add model", StepTimeout), "The API Models tab did not load. Log:\n" + _app.ReadLog());
	}

	private async Task CloseSettingsAsync(Process process)
	{
		Assert.True(await _clicker.ClickAsync(process, "Close settings", StepTimeout));
		Assert.True(await _clicker.WaitForButtonGoneAsync(process, "Close settings", StepTimeout));
	}

	/// <summary>Adds a row and fills it as the User would; the API key stays on Create new….</summary>
	private async Task FillNewRowAsync(Process process)
	{
		Assert.True(await _clicker.ClickAsync(process, "Add model", StepTimeout));
		Assert.True(await _clicker.SetTextAsync(process, "Display name", "Flash", StepTimeout));
		Assert.True(await _clicker.SetTextAsync(process, "Endpoint URL", "https://openrouter.ai/api/v1", StepTimeout));
		Assert.True(await _clicker.SetTextAsync(process, "Model name", "deepseek/flash", StepTimeout));
		// Tier, context window and max output sit in the row's collapsed Advanced expander: UI Automation does not see them until it is open.
		Assert.True(_expanders.TrySet(process, "ApiModelAdvanced", expand: true), "The Advanced expander of the row was not found. Log:\n" + _app.ReadLog());
		Assert.True(await _expanders.WaitForStateAsync(process, "ApiModelAdvanced", System.Windows.Automation.ExpandCollapseState.Expanded, StepTimeout));
		Assert.True(await _combos.SelectAsync(process, "API key", Create, StepTimeout), "The Create new… entry was not found. Log:\n" + _app.ReadLog());
		Assert.True(await _combos.SelectAsync(process, "Orchestration tier", "1 Haiku", StepTimeout), "The tier was not found. Log:\n" + _app.ReadLog());
	}

	private async Task WaitForAsync(Func<bool> condition, string what)
	{
		var deadline = DateTime.UtcNow + StepTimeout;
		while (DateTime.UtcNow < deadline && !condition())
			await Task.Delay(100);

		Assert.True(condition(), $"{what}. Log:\n" + _app.ReadLog());
	}

	// TC.AM.23
	[Fact]
	public async Task TC_AM_23_AddARow_CreateNewKey_Save_TheRowSurvivesReopening_AndTheKeyIsNowhereInTheUi()
	{
		using var process = await StartAsync(Dialogs("key:or-test=" + KeyValue));
		try
		{
			await OpenApiModelsTabAsync(process);
			await FillNewRowAsync(process);
			Assert.True(await _clicker.ClickAsync(process, "Save settings", StepTimeout));

			await WaitForAsync(() => _app.ReadLog().Contains("dialog 'New API key' (\"Key\") answered with key:or-test", StringComparison.Ordinal), "The key dialog was not answered");
			await WaitForAsync(() => _keys.Load("or-test") == KeyValue && _registry.Find("api:flash") != null, "The key and the model did not reach the daemon");
			var stored = _registry.Find("api:flash")!;
			Assert.Equal(("Flash", "https://openrouter.ai/api/v1", "deepseek/flash", "or-test", 1), (stored.DisplayName, stored.EndpointUrl, stored.ModelName, stored.ApiKeyName, stored.Tier));

			// Close and open again: the row comes back from the daemon.
			await CloseSettingsAsync(process);
			await OpenApiModelsTabAsync(process);
			await WaitForAsync(() => _clicker.GetText(process, "Display name") == "Flash", "The reopened tab did not show the row");
			Assert.Equal("deepseek/flash", _clicker.GetText(process, "Model name"));

			// The key value is nowhere: not in the UI Automation tree, not in the app's log.
			Assert.False(_clicker.TextExists(process, KeyValue), "The key value is in the UI Automation tree.");
			Assert.DoesNotContain(KeyValue, _app.ReadLog());
			Assert.DoesNotContain("[ERR]", _app.ReadLog());

			// The model is in the picker's API group (the catalog is reloaded on catalog.changed).
			await CloseSettingsAsync(process);
			var lines = await _combos.ReadLinesAsync(process, "Model", StepTimeout);
			var names = lines.Select(l => l.Name).ToList();
			var header = names.IndexOf("API");
			Assert.True(header >= 0 && names.IndexOf("Flash") > header, "The picker has no API group with Flash. Lines: " + string.Join(" | ", names));
		}
		finally
		{
			_app.Stop(process);
		}
	}

	// TC.AM.24
	[Fact]
	public async Task TC_AM_24_CancellingTheKeyDialog_AbortsTheSave_AndNothingIsStored()
	{
		using var process = await StartAsync(Dialogs("cancel", "choice:discard"));
		try
		{
			await OpenApiModelsTabAsync(process);
			await FillNewRowAsync(process);
			Assert.True(await _clicker.ClickAsync(process, "Save settings", StepTimeout));

			await WaitForAsync(() => _app.ReadLog().Contains("dialog 'New API key' (\"Key\") answered with cancel", StringComparison.Ordinal), "The key dialog was not cancelled");
			await Task.Delay(500);
			Assert.Empty(_keys.ListNames());
			Assert.Empty(_registry.GetAll());
			Assert.Equal("Flash", _clicker.GetText(process, "Display name")); // the tab keeps its edits

			// Closing asks about the unsaved edits; the script discards them. Reopening shows no new row.
			Assert.True(await _clicker.ClickAsync(process, "Close settings", StepTimeout));
			Assert.True(await _clicker.WaitForButtonGoneAsync(process, "Close settings", StepTimeout));
			await OpenApiModelsTabAsync(process);
			Assert.Null(_clicker.GetText(process, "Display name")); // a text box, not a button: Exists() only looks for buttons; no row is left after the cancelled Save
			Assert.Empty(_keys.ListNames());
			Assert.DoesNotContain("[ERR]", _app.ReadLog());
		}
		finally
		{
			_app.Stop(process);
		}
	}
}


