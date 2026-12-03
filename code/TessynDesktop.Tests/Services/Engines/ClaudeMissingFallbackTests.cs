using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Tests.Codex.Engine;
using TessynDesktop.Tests.Codex.Fakes;
using Xunit;

namespace TessynDesktop.Tests.Services.Engines;

/// <summary>
/// TC.CX.47–TC.CX.54 (FR.33.21, FR.12.37): what runs when the Claude CLI is not installed. The state table, the default GPT model that
/// <c>default</c> resolves to (and that nothing stored is rewritten), the catalog the pickers read, the pinned Claude session, and the
/// fail-fast setup messages. The real policy over the Codex fixture (GPT list from the fake app-server), a stub Claude probe and a fake Codex lookup.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ClaudeMissingFallbackTests : IAsyncLifetime
{
	private const string CodexExe = @"C:\Codex\codex.exe";

	private readonly CodexServicesFixture _f = new();
	private readonly FakeCodexLocatorEnvironment _codexEnv = new();
	private readonly StubClaude _claude = new();

	public Task InitializeAsync()
	{
		_f.Settings.Settings.CodexPath = CodexExe;
		_codexEnv.Files.Add(CodexExe);
		return Task.CompletedTask;
	}

	public async Task DisposeAsync() => await _f.DisposeAsync();

	private EngineFallbackPolicy Policy() => new(_claude, _f.Settings, _f.Models, new global::TessynDesktop.Codex.CodexExecutableLocator(_codexEnv));

	private SessionModelSettings Settings() => new(_f.Settings, _f.Claude, _f.Models, Policy());

	private static SessionNodeModel Node(string? model = null) => new() { Name = "n", FileName = "n.txt", ModelId = model, WorkingDirectory = @"C:\Proj\Alpha" };

	// ── TC.CX.47 — the state table ───────────────────────────────────────────────────────────

	[Theory]
	[InlineData(true, true, true)]
	[InlineData(true, false, false)]
	public async Task Claude_found_is_Normal_whatever_Codex_does(bool claude, bool codex, bool gptModels)
	{
		await Arrange(claude, codex, gptModels);

		Assert.Equal(EngineFallbackMode.Normal, Policy().Get().Mode);
	}

	[Fact]
	public async Task Claude_missing_Codex_found_with_GPT_models_is_CodexDefault_with_the_catalogs_default_model()
	{
		await Arrange(claude: false, codex: true, gptModels: true);

		var state = Policy().Get();

		Assert.Equal(EngineFallbackMode.CodexDefault, state.Mode);
		Assert.Equal("gpt-x-sol", state.DefaultGptModelId);
		Assert.Null(state.SetupMessage);
	}

	[Fact]
	public async Task Claude_missing_Codex_found_without_GPT_models_needs_a_sign_in()
	{
		await Arrange(claude: false, codex: true, gptModels: false);

		var state = Policy().Get();

		Assert.Equal(EngineFallbackMode.NeedsCodexSignIn, state.Mode);
		Assert.Equal(Constants.SessionEngines.Texts.CodexNotSignedIn, state.SetupMessage);
	}

	[Fact]
	public async Task Neither_CLI_is_NoEngine_with_the_setup_message()
	{
		await Arrange(claude: false, codex: false, gptModels: false);

		var state = Policy().Get();

		Assert.Equal(EngineFallbackMode.NoEngine, state.Mode);
		Assert.StartsWith("No AI engine found. Install Claude Code (https://docs.claude.com/claude-code) or Codex (https://developers.openai.com/codex)", state.SetupMessage);
	}

	// ── TC.CX.48 / TC.CX.49 — default resolves to the default GPT model; nothing stored changes ──

	[Fact]
	public async Task Default_everywhere_resolves_to_the_default_GPT_model_and_runs_on_Codex_without_rewriting_anything_stored()
	{
		await Arrange(claude: false, codex: true, gptModels: true);
		var sut = Settings();
		var directory = new DirectoryNodeModel { Path = @"C:\Proj\Alpha" };
		_f.Settings.Settings.Tree.Add(directory);

		var noModel      = Node();
		var storedDefault = Node("default");

		Assert.Equal("gpt-x-sol", sut.ResolveTurn(noModel, null).ModelId);
		Assert.Equal("gpt-x-sol", sut.ResolveTurn(storedDefault, null).ModelId);
		Assert.Equal("gpt-x-sol", sut.ResolveTurn(Node(FixedClaudeModels.Opus), new TurnOptionsModel("default", null)).ModelId);
		Assert.Equal("gpt-x-sol", sut.ResolveSession(noModel).ModelId);
		Assert.Equal(Constants.SessionEngines.Codex, _f.Selector.SelectEngineId(noModel, sut.ResolveTurn(noModel, null).ModelId));

		Assert.Null(noModel.ModelId);
		Assert.Equal("default", storedDefault.ModelId);
		Assert.Equal(string.Empty, directory.SelectedModelId);
		Assert.Equal(string.Empty, _f.Settings.Settings.SelectedModelId);
	}

	[Fact]
	public async Task The_shown_model_stays_default_and_a_default_sent_back_pins_nothing()
	{
		await Arrange(claude: false, codex: true, gptModels: true);
		var sut  = Settings();
		var node = Node();

		Assert.Null(sut.ResolveShown(node).ModelId);   // clients show null as "default"
		Assert.False(sut.RecordPicks(node, new TurnOptionsModel("default", null)));
		Assert.Null(node.ModelId);
	}

	[Fact]
	public async Task The_directory_and_app_models_still_win_over_the_substitute()
	{
		await Arrange(claude: false, codex: true, gptModels: true);
		_f.Settings.Settings.SelectedModelId = FixedClaudeModels.Sonnet;

		Assert.Equal(FixedClaudeModels.Sonnet, Settings().ResolveTurn(Node(), null).ModelId);
	}

	// ── TC.CX.50 — a session pinned to a Claude model keeps its pin ──────────────────────────

	[Theory]
	[InlineData(FixedClaudeModels.Opus)]
	[InlineData(FixedClaudeModels.Local)]
	public async Task A_session_pinned_to_a_Claude_engine_model_keeps_its_pin_and_still_runs_on_Claude(string pin)
	{
		await Arrange(claude: false, codex: true, gptModels: true);
		var sut  = Settings();
		var node = Node(pin);

		Assert.Equal(pin, sut.ResolveTurn(node, null).ModelId);
		Assert.Equal(Constants.SessionEngines.Claude, _f.Selector.SelectEngineId(node, sut.ResolveTurn(node, null).ModelId));
		Assert.Equal(pin, sut.ResolveShown(node).ModelId);
		Assert.False(sut.RecordPicks(node, new TurnOptionsModel(pin, null)));
		Assert.Equal(pin, node.ModelId);
	}

	// ── TC.CX.51 — the catalog the pickers read ──────────────────────────────────────────────

	[Fact]
	public async Task The_catalog_in_the_Codex_default_state_tags_Default_codex_and_lists_no_Claude_engine_model()
	{
		await Arrange(claude: false, codex: true, gptModels: true);

		var models = (await Catalog()) ["models"]!.AsArray();

		Assert.Equal("default", (string?)models[0]!["id"]);
		Assert.Equal("codex", (string?)models[0]!["engine"]);
		Assert.Equal(["low", "medium", "high", "xhigh"], models[0]!["efforts"]!.AsArray().Select(e => (string?)e!["id"]).ToArray()[..4]);
		Assert.Equal(["default", "gpt-x-sol", "gpt-x-astra", "gpt-x-luna"], models.Select(m => (string?)m!["id"]).ToArray());
		Assert.All(models.Skip(1), m => Assert.Equal("codex", (string?)m!["engine"]));
	}

	[Theory]
	[InlineData(true, true, true)]     // Normal: both
	[InlineData(true, false, false)]   // Normal: Claude only
	[InlineData(false, true, false)]   // Needs sign-in
	[InlineData(false, false, false)]  // No engine
	public async Task In_every_other_state_the_catalog_is_as_before(bool claude, bool codex, bool gptModels)
	{
		await Arrange(claude, codex, gptModels);

		var models = (await Catalog()) ["models"]!.AsArray();

		Assert.Equal("claude", (string?)models[0]!["engine"]);
		Assert.Contains(models, m => (string?)m!["id"] == FixedClaudeModels.Opus);
		Assert.Contains(models, m => (string?)m!["id"] == FixedClaudeModels.Local);
	}

	// ── TC.CX.52 / TC.CX.53 — fail fast ──────────────────────────────────────────────────────

	[Fact]
	public async Task With_no_engine_every_Claude_turn_fails_fast_with_the_setup_message_whatever_the_model()
	{
		await Arrange(claude: false, codex: false, gptModels: false);
		using var env = new ProfileSwitchEnv();
		var resolver = Resolver(env);

		foreach (var model in new string?[] { null, "default", FixedClaudeModels.Opus })
		{
			var ex = await Assert.ThrowsAsync<TdcpException>(() => resolver.ResolveAsync(Session(env, "N" + model, model), null));
			Assert.Equal(Constants.SessionEngines.Texts.NoEngine, ex.Message);
		}
	}

	[Fact]
	public async Task With_Codex_found_but_not_signed_in_a_Default_turn_says_to_sign_in_and_an_explicit_Claude_model_does_not()
	{
		await Arrange(claude: false, codex: true, gptModels: false);
		using var env = new ProfileSwitchEnv();
		var resolver = Resolver(env);

		var ex = await Assert.ThrowsAsync<TdcpException>(() => resolver.ResolveAsync(Session(env, "D"), null));
		Assert.Equal(Constants.SessionEngines.Texts.CodexNotSignedIn, ex.Message);

		var pinned = Session(env, "P", FixedClaudeModels.Opus);
		var settings = await resolver.ResolveAsync(pinned, null);   // not a setup problem: the launch error comes later, from the process manager
		Assert.Equal(FixedClaudeModels.Opus, settings.ModelId);
	}

	// ── TC.CX.54 — both CLIs, and Claude only: unchanged ─────────────────────────────────────

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task With_Claude_found_default_stays_no_flag_and_a_turn_is_not_refused(bool codex)
	{
		await Arrange(claude: true, codex, gptModels: codex);
		using var env = new ProfileSwitchEnv();

		var settings = await Resolver(env).ResolveAsync(Session(env, "N"), null);

		Assert.Null(settings.ModelId);
		Assert.Null(Settings().ResolveTurn(Node(), null).ModelId);
	}

	// ── helpers ──────────────────────────────────────────────────────────────────────────────

	private async Task Arrange(bool claude, bool codex, bool gptModels)
	{
		_claude.Found = claude;
		if (!codex)
			_codexEnv.Files.Remove(CodexExe);
		if (gptModels)
			await _f.LoadCatalogAsync("codex_1");
	}

	private static SessionNodeModel Session(ProfileSwitchEnv env, string name, string? model = null)
	{
		var node = env.AddSession(name);
		node.ModelId = model;
		return node;
	}

	private TurnSettingsResolver Resolver(ProfileSwitchEnv env) =>
		new(env.Settings, env.Turns, env.ProfileService, new FakeModelServiceForTurnService(),
			new ProfileLabelService(env.ProfileService, env.Settings), env.Resolver, new SessionModelSettings(env.Settings, null, _f.Models, Policy()), fallback: Policy());

	private async Task<JsonNode> Catalog()
	{
		var module = new CatalogRpcModule(_f.Claude, _f.Settings, new ProfileLabelService(new FakeProfileServiceForTurnService(), _f.Settings),
			_f.Models, _f.Profiles, fallback: Policy());
		return (await RemoteTestHelpers.CallAsync(module, "catalog.get", "{}"))!;
	}

	private sealed class StubClaude : IClaudeCliAvailability
	{
		public bool Found { get; set; }

		public bool IsAvailable() => Found;
	}
}
