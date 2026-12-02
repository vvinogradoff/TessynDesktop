using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Tests;

/// <summary>The model picker with API models (FR.34.9; TC.AM.30, TC.AM.38).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiModelPickerTests
{
	private static string Describe(SelectorOptionViewModel line) => line.Kind == SelectorOptionKind.Header ? "## " + line.Label : line.Id;

	[Fact]
	public void TC_AM_30_the_picker_is_default_claude_gpt_local_and_then_api_each_under_its_header()
	{
		var lines = ModelPickerList.Models(CodexCatalogs.FixtureCWithApi());

		Assert.Equal(
			["default", "## Claude", "claude-opus-4-8", "## GPT (ChatGPT plan)", "gpt-x-sol", "gpt-x-astra", "gpt-x-luna", "## Local", "qwen3", "## API", "api:deepseek-v4-flash", "api:glm-oa"],
			lines.Select(Describe));
		Assert.Equal("API", Constants.Codex.ApiGroup);
	}

	[Fact]
	public void TC_AM_30_an_api_model_added_to_a_claude_only_catalog_makes_the_headers_appear()
	{
		var claudeOnly = CodexCatalogs.ClaudeOnly();
		Assert.DoesNotContain(ModelPickerList.Models(claudeOnly), l => l.Kind == SelectorOptionKind.Header);

		var withApi = claudeOnly with { Models = [.. claudeOnly.Models, new ModelOptionDto("api:deepseek-v4-flash", "DeepSeek V4 Flash", ModelProvider.Api)] };
		var lines = ModelPickerList.Models(withApi);

		Assert.Equal(["default", "## Claude", "claude-opus-4-8", "## API", "api:deepseek-v4-flash"], lines.Select(Describe));
	}

	[Fact]
	public void TC_AM_30_an_api_model_is_never_listed_under_claude()
	{
		var lines = ModelPickerList.Models(CodexCatalogs.FixtureCWithApi());
		var claudeGroup = lines.SkipWhile(l => l.Label != "Claude").Skip(1).TakeWhile(l => l.Kind != SelectorOptionKind.Header);

		Assert.DoesNotContain(claudeGroup, l => l.Id.StartsWith("api:"));
	}

	[Fact]
	public void TC_AM_30_efforts_are_the_claude_list_with_reasoning_and_only_default_without()
	{
		var catalog = CodexCatalogs.FixtureCWithApi();
		var global  = ModelPickerList.GlobalEfforts(catalog);
		var lines   = ModelPickerList.Models(catalog);
		var deepseek = lines.Single(l => l.Id == "api:deepseek-v4-flash");
		var glm      = lines.Single(l => l.Id == "api:glm-oa");

		Assert.Equal(["default", "max", "high", "medium", "low"], ModelPickerList.EffortsFor(deepseek, global).Select(e => e.Id));
		Assert.Equal(["default"], ModelPickerList.EffortsFor(glm, global).Select(e => e.Id));
	}

	[Fact]
	public void TC_AM_30_the_option_carries_the_api_provider_and_the_claude_engine()
	{
		var option = ModelPickerList.Models(CodexCatalogs.FixtureCWithApi()).Single(l => l.Id == "api:deepseek-v4-flash");

		Assert.Equal(ModelProvider.Api, option.Provider);
		Assert.Equal(RemoteProtocol.Engines.Claude, ModelPickerList.EngineOf(option));
		Assert.False(option.IsCodex);
		Assert.Equal("DeepSeek V4 Flash", option.ToolTip);
	}

	[Fact]
	public void TC_AM_38_the_profile_picker_for_an_api_model_lists_the_claude_profiles()
	{
		var catalog  = CodexCatalogs.FixtureCWithApi();
		var profiles = ModelPickerList.Profiles(catalog);
		var option   = ModelPickerList.Models(catalog).Single(l => l.Id == "api:deepseek-v4-flash");

		var shown = ModelPickerList.ProfilesFor(option, profiles);

		Assert.Equal(["default", "profile_1"], shown.Select(p => p.Id));   // the ChatGPT profile is not offered
	}
}
