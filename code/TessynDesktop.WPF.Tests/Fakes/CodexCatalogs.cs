using TessynDesktop.Models;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.Tests.Fakes;

/// <summary>
/// The catalog of fixture C (TC.CX.01) as <c>catalog.get</c> sends it: Claude models, the GPT models of the fake app-server (<c>gpt-x-sol</c> default with
/// low to xhigh, <c>gpt-x-astra</c> low to max, <c>gpt-x-luna</c> low and medium) listed out of order to prove the default goes first, a local model,
/// and the Claude and ChatGPT profiles.
/// </summary>
/// <remarks>Created by Claude</remarks>
public static class CodexCatalogs
{
	public const string ChatGptProfile = "codex_1";
	public const string ChatGptName = "ChatGPT · u@example.com";

	public static readonly ModelEffortDto[] ClaudeEfforts = [new("max"), new("high"), new("medium"), new("low")];

	public static CatalogResult FixtureC(string? gptHint = null, bool withGpt = true)
	{
		var models = new List<ModelOptionDto>
		{
			new("default", "Default", null),
			new("claude-opus-4-8", "Opus 4.8", ModelProvider.Anthropic, RemoteProtocol.Engines.Claude, ClaudeEfforts),
		};
		var profiles = new List<ProfileOptionDto> { new("default", "[Sys] Default"), new("profile_1", "Work") };
		if (withGpt)
		{
			models.Add(new("gpt-x-astra", "GPT-X Astra", ModelProvider.OpenAI, RemoteProtocol.Engines.Codex,
				[new("low", "Fast"), new("medium", "Balanced"), new("high", "Deep"), new("max", "Deepest")], Upgrade: "gpt-x-astra-2"));
			models.Add(new("gpt-x-sol", "GPT-X Sol", ModelProvider.OpenAI, RemoteProtocol.Engines.Codex,
				[new("low", "Fast answers"), new("medium", "Balanced"), new("high", "Thorough"), new("xhigh", "Most thorough")], IsDefault: true));
			models.Add(new("gpt-x-luna", "GPT-X Luna", ModelProvider.OpenAI, RemoteProtocol.Engines.Codex, [new("low", "Fast"), new("medium", "Balanced")]));
			profiles.Add(new(ChatGptProfile, ChatGptName, RemoteProtocol.Engines.Codex, "plus"));
		}

		models.Add(new("qwen3", "Qwen 3", ModelProvider.Ollama, RemoteProtocol.Engines.Claude, ClaudeEfforts));
		return new CatalogResult(models, ["default", "max", "high", "medium", "low"], profiles, GptHint: gptHint);
	}

	/// <summary>
	/// Fixture C with two API models after the local one (FR.34.9): one with reasoning (the Claude efforts) and one without (no efforts), as
	/// <c>catalog.get</c> sends them.
	/// </summary>
	public static CatalogResult FixtureCWithApi()
	{
		var catalog = FixtureC();
		return catalog with
		{
			Models =
			[
				.. catalog.Models,
				new("api:deepseek-v4-flash", "DeepSeek V4 Flash", ModelProvider.Api, RemoteProtocol.Engines.Claude, ClaudeEfforts),
				new("api:glm-oa", "GLM OA", ModelProvider.Api, RemoteProtocol.Engines.Claude, []),
			],
		};
	}

	/// <summary>
	/// FR.33.21: the catalog of a daemon with no Claude CLI and Codex ready: Default is tagged <c>codex</c> and carries the default GPT model's efforts, no
	/// model of the Claude engine is listed, and the Claude profile is still sent (the picker must filter it out by engine).
	/// </summary>
	public static CatalogResult CodexDefault()
	{
		var fixture = FixtureC();
		var sol = fixture.Models.Single(m => m.Id == "gpt-x-sol");
		return fixture with
		{
			Models =
			[
				new ModelOptionDto("default", "Default", null, RemoteProtocol.Engines.Codex, sol.Efforts),
				.. fixture.Models.Where(m => m.Engine == RemoteProtocol.Engines.Codex),
			],
		};
	}

	/// <summary>A Claude-only catalog, as a daemon without Codex sends it.</summary>
	public static CatalogResult ClaudeOnly() => new(
		[new ModelOptionDto("default", "Default", null), new ModelOptionDto("claude-opus-4-8", "Opus 4.8", ModelProvider.Anthropic, RemoteProtocol.Engines.Claude, ClaudeEfforts)],
		["default", "max", "high", "medium", "low"],
		[new ProfileOptionDto("default", "[Sys] Default")]);
}
