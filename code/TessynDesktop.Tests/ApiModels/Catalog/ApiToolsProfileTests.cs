using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Tests.Services;

namespace TessynDesktop.Tests.ApiModels.Catalog;

/// <summary>
/// The Tools popup for API models (FR.34.21): the resolver, the two stored selections of a folder and the CLI mapping (TC.AM.66, 67, 68).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiToolsProfileTests : IDisposable
{
	private static ClaudeModelInfo ApiModel() => new("api:deepseek-v4-flash", string.Empty, "DeepSeek V4 Flash", ModelProvider.Api);
	private static ClaudeModelInfo OllamaModel() => new("qwen3:8b", string.Empty, "qwen3:8b", ModelProvider.Ollama);
	private static ClaudeModelInfo ClaudeModel() => new("claude-opus-5-5", "opus", "Opus 5.5");

	private readonly TreeMutationTestEnv _env = new();
	private readonly LocalToolsService _service;
	private readonly DirectoryNodeModel _dir;

	public ApiToolsProfileTests()
	{
		_service = new LocalToolsService(_env.Registry, _env.Settings);
		_dir     = _env.AddDirectory("proj");
	}

	public void Dispose() => _env.Dispose();

	// ---- TC.AM.66: the resolver and the CLI mapping ----

	[Fact]
	public void TC_AM_66_the_api_default_is_all_tools_no_tools_flag_no_strict_mcp_config_and_the_full_mcp_config()
	{
		var resolution = LocalToolProfileResolver.Resolve(ApiModel(), _dir);

		Assert.Null(resolution);   // null is the unrestricted run (FR.34.21)
		var args = ClaudeProcessManager.BuildArguments(null, "api:deepseek-v4-flash", mcpConfigPath: @"C:\mcp\n1.json", localToolSpec: resolution?.ToolSpec, strictMcpConfig: resolution is not null);
		Assert.DoesNotContain("--tools", args);
		Assert.DoesNotContain("--strict-mcp-config", args);
		Assert.Contains("--mcp-config", args);
	}

	[Fact]
	public void TC_AM_66_a_saved_selection_gives_tools_with_the_names_and_strict_mcp_config()
	{
		_dir.ApiToolProfile = new LocalToolProfileModel { NativeTools = ["Read", "Grep"], IncludeCmxMcp = true, IncludedExternalMcpServerIds = ["mcp-1"] };

		var resolution = LocalToolProfileResolver.Resolve(ApiModel(), _dir)!;

		Assert.Equal(["Read", "Grep"], resolution.ToolSpec.NativeToolNames);
		Assert.True(resolution.IncludeCmxMcp);
		Assert.Equal(["mcp-1"], resolution.IncludedExternalMcpServerIds);
		var args = ClaudeProcessManager.BuildArguments(null, "api:deepseek-v4-flash", mcpConfigPath: @"C:\mcp\n1.json", localToolSpec: resolution.ToolSpec, strictMcpConfig: true);
		Assert.Contains("--tools \"Read Grep\"", args);
		Assert.Contains("--strict-mcp-config", args);
	}

	[Fact]
	public void TC_AM_66_a_claude_model_is_never_restricted_and_an_ollama_model_keeps_its_own_default()
	{
		_dir.ApiToolProfile = new LocalToolProfileModel { NativeTools = ["Read"] };

		Assert.Null(LocalToolProfileResolver.Resolve(ClaudeModel(), _dir));
		Assert.Equal(Constants.LocalTools.DefaultNativeTools, LocalToolProfileResolver.Resolve(OllamaModel(), _dir)!.ToolSpec.NativeToolNames);   // the API selection does not leak into local
	}

	// ---- TC.AM.68: the master switch ----

	[Fact]
	public void TC_AM_68_master_off_means_all_tools_whatever_the_saved_selection_and_on_applies_it_again()
	{
		_service.Set(_dir.NodeId, enabled: true, ["Read"], includeCmxMcp: false, [], RemoteProtocolKind.Api);
		Assert.Equal(["Read"], LocalToolProfileResolver.Resolve(ApiModel(), _dir)!.ToolSpec.NativeToolNames);

		_service.Set(_dir.NodeId, enabled: false, ["Read"], includeCmxMcp: false, [], RemoteProtocolKind.Api);
		Assert.Null(LocalToolProfileResolver.Resolve(ApiModel(), _dir));
		Assert.Equal(["Read"], _dir.ApiToolProfile!.NativeTools);   // the selection is kept when switched off

		_service.Set(_dir.NodeId, enabled: true, ["Read"], includeCmxMcp: false, [], RemoteProtocolKind.Api);
		Assert.Equal(["Read"], LocalToolProfileResolver.Resolve(ApiModel(), _dir)!.ToolSpec.NativeToolNames);
	}

	// ---- TC.AM.67: separate selections ----

	[Fact]
	public void TC_AM_67_one_folder_holds_a_local_and_an_api_selection_and_editing_one_leaves_the_other()
	{
		_env.Settings.Settings.ExternalMcpServers.Add(new ExternalMcpServerModel { Id = "mcp-1", DisplayName = "Linear" });

		_service.Set(_dir.NodeId, enabled: true, ["Read", "Bash"], includeCmxMcp: false, [], kind: "local");
		_service.Set(_dir.NodeId, enabled: false, ["Grep"], includeCmxMcp: true, ["mcp-1"], kind: "api");

		var local = _service.Get(_dir.NodeId, "local");
		var api   = _service.Get(_dir.NodeId, "api");
		Assert.Equal((true, false), (local.Enabled, local.IncludeCmxMcp));
		Assert.Equal(["Read", "Bash"], local.NativeTools);
		Assert.Equal((false, true), (api.Enabled, api.IncludeCmxMcp));
		Assert.Equal(["Grep"], api.NativeTools);
		Assert.Equal(["mcp-1"], api.IncludedMcpServerIds);

		_service.Set(_dir.NodeId, enabled: true, ["Glob"], includeCmxMcp: false, [], kind: "local");

		Assert.Equal(["Grep"], _service.Get(_dir.NodeId, "api").NativeTools);
		Assert.Equal(["Glob"], _service.Get(_dir.NodeId).NativeTools);   // no kind is the local selection, as before
		Assert.Equal(["Glob"], _dir.LocalToolProfile!.NativeTools);
		Assert.Equal(["Grep"], _dir.ApiToolProfile!.NativeTools);
	}

	[Fact]
	public void TC_AM_67_an_api_folder_without_a_saved_selection_offers_everything_with_the_master_switch_off()
	{
		_env.Settings.Settings.ExternalMcpServers.Add(new ExternalMcpServerModel { Id = "mcp-1", DisplayName = "Linear" });

		var api = _service.Get(_dir.NodeId, "api");

		Assert.False(api.Enabled);
		Assert.Equal(Constants.LocalTools.Catalog, api.NativeTools);
		Assert.True(api.IncludeCmxMcp);
		Assert.Equal(["mcp-1"], api.IncludedMcpServerIds);
		Assert.Null(_dir.ApiToolProfile);                                     // reading stores nothing
		Assert.True(_service.Get(_dir.NodeId, "local").Enabled);              // the local default is untouched
	}

	[Fact]
	public void TC_AM_67_an_unknown_kind_is_refused()
	{
		Assert.Throws<TdcpInvalidParamsException>(() => _service.Get(_dir.NodeId, "cloud"));
		Assert.Throws<TdcpInvalidParamsException>(() => _service.Set(_dir.NodeId, true, [], false, [], "cloud"));
	}

	private static class RemoteProtocolKind
	{
		public const string Api = "api";
	}
}
