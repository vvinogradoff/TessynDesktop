using System.Text.Json.Nodes;
using TessynDesktop.Services.ApiModels.Translation;

namespace TessynDesktop.Tests.ApiModels.Translation;

/// <summary>
/// The per-model options of the definition (FR.34.2, FR.34.16): <c>SupportsReasoning</c> off and <c>SupportsVision</c> off. The rest of the
/// TC.AM.52-60 cases are the existing translator test classes (see their <c>TC</c> traits).
/// </summary>
public class TranslationOptionsTests
{
	private const string Model = "z-ai/glm-test";
	private const string Placeholder = "[image omitted: this model has no image input]";
	private const string Png = """{"type":"image","source":{"type":"base64","media_type":"image/png","data":"iVBORw0KGgo="}}""";

	private readonly AnthropicToOpenAiRequestTranslator _translator = new();

	private JsonObject Translate(string anthropic, ApiModelTranslationOptions options) =>
		JsonNode.Parse(_translator.Translate(anthropic, options).Json)!.AsObject();

	[Trait("TC", "AM.53")]
	[Theory]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"thinking":{"type":"adaptive"},"output_config":{"effort":"high"}}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"thinking":{"type":"enabled","budget_tokens":4000}}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"output_config":{"effort":"max"}}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}]}""")]
	public void TC_AM_53_SupportsReasoning_off_always_sends_reasoning_disabled(string request)
	{
		var actual = Translate(request, new ApiModelTranslationOptions(Model, SupportsReasoning: false));

		Assert.Equal(false, (bool)actual["reasoning"]!["enabled"]!);
		Assert.Single(actual["reasoning"]!.AsObject());
	}

	[Trait("TC", "AM.53")]
	[Fact]
	public void TC_AM_53_SupportsReasoning_on_still_maps_the_effort()
	{
		var actual = Translate(
			"""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"thinking":{"type":"adaptive"},"output_config":{"effort":"high"}}""",
			new ApiModelTranslationOptions(Model));

		Assert.Equal("high", (string)actual["reasoning"]!["effort"]!);
	}

	[Trait("TC", "AM.60")]
	[Fact]
	public void TC_AM_60_Vision_off_turns_a_user_image_into_the_placeholder()
	{
		var actual = Translate(
			$$$"""{"max_tokens":9,"messages":[{"role":"user","content":[{"type":"text","text":"look"},{{{Png}}}]}]}""",
			new ApiModelTranslationOptions(Model, SupportsVision: false));

		var content = actual["messages"]![0]!["content"]!.AsArray();
		Assert.DoesNotContain(content, p => (string)p!["type"]! == "image_url");
		Assert.Equal(Placeholder, (string)content[1]!["text"]!);
		Assert.DoesNotContain("iVBOR", actual.ToJsonString());
	}

	[Trait("TC", "AM.60")]
	[Fact]
	public void TC_AM_60_Vision_off_turns_an_image_in_a_tool_result_into_the_placeholder_text()
	{
		var actual = Translate(
			$$$"""
			{"max_tokens":9,"messages":[
			 {"role":"assistant","content":[{"type":"tool_use","id":"toolu_1","name":"Read","input":{}}]},
			 {"role":"user","content":[{"type":"tool_result","tool_use_id":"toolu_1","content":[{"type":"text","text":"a screenshot"},{{{Png}}}]}]}]}
			""",
			new ApiModelTranslationOptions(Model, SupportsVision: false));

		var messages = actual["messages"]!.AsArray();
		var tool = messages.Single(m => (string)m!["role"]! == "tool")!;
		Assert.Contains(Placeholder, (string)tool["content"]!);
		Assert.DoesNotContain("image_url", actual.ToJsonString());
		Assert.Equal(2, messages.Count); // no extra user message for an image that was not sent
	}

	[Trait("TC", "AM.60")]
	[Fact]
	public void TC_AM_60_Vision_on_moves_a_tool_result_image_to_the_next_user_message()
	{
		var actual = Translate(
			$$$"""
			{"max_tokens":9,"messages":[
			 {"role":"assistant","content":[{"type":"tool_use","id":"toolu_1","name":"Read","input":{}}]},
			 {"role":"user","content":[{"type":"tool_result","tool_use_id":"toolu_1","content":[{"type":"text","text":"a screenshot"},{{{Png}}}]}]}]}
			""",
			new ApiModelTranslationOptions(Model, SupportsVision: true));

		var messages = actual["messages"]!.AsArray();
		Assert.Equal("tool", (string)messages[1]!["role"]!);
		var user = messages[2]!;
		Assert.Equal("user", (string)user["role"]!);
		Assert.Contains(user["content"]!.AsArray(), p => (string)p!["type"]! == "image_url");
	}

	[Trait("TC", "AM.56")]
	[Fact]
	public void TC_AM_56_The_provider_cost_is_dropped_from_the_usage_the_cli_reads()
	{
		var response = new OpenAiToAnthropicResponseTranslator().Translate(
			"""{"id":"gen-1","model":"m","choices":[{"index":0,"finish_reason":"stop","message":{"role":"assistant","content":"hi"}}],"usage":{"prompt_tokens":10,"completion_tokens":2,"cost":0.0123}}""",
			new ApiModelTranslationOptions(Model));

		Assert.DoesNotContain("cost", response.Body);
		Assert.Equal(typeof(ApiModelUsage).GetProperties().Select(p => p.Name).Contains("Cost"), false);
	}
}
