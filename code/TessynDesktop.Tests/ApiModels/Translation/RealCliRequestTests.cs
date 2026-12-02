using System.Text.Json.Nodes;
using TessynDesktop.Services.ApiModels.Translation;

namespace TessynDesktop.Tests.ApiModels.Translation;

/// <summary>Requests the real claude CLI 2.1.322 sent (scrubbed captures) through the request translator.</summary>
public class RealCliRequestTests
{
	private const string Model = "provider/model-x";

	private readonly AnthropicToOpenAiRequestTranslator _translator = new();

	public static IEnumerable<object[]> Captures() =>
	[
		["R2-tool-loop"],
		["R3-tool-reference"],
		["R4-image-tool-result"],
	];

	private TranslatedRequest Translate(string capture) =>
		_translator.Translate(TranslationFixtures.Cli(capture + ".request.json"), new ApiModelTranslationOptions(Model));

	/// <summary>The structural rules an OpenAI-style provider enforces.</summary>
	private static void AssertValidChatRequest(JsonObject request)
	{
		var messages = request["messages"]!.AsArray();
		var knownCalls = new HashSet<string>();
		foreach (var message in messages)
		{
			var role = (string)message!["role"]!;
			Assert.Contains(role, new[] { "system", "user", "assistant", "tool" });
			switch (role)
			{
				case "assistant":
					foreach (var call in message["tool_calls"]?.AsArray() ?? [])
					{
						knownCalls.Add((string)call!["id"]!);
						Assert.NotNull(JsonNode.Parse((string)call["function"]!["arguments"]!));
					}

					break;
				case "tool":
					Assert.Contains((string)message["tool_call_id"]!, knownCalls);
					Assert.True(message["content"] is JsonValue);
					break;
			}
		}
	}

	[Theory]
	[MemberData(nameof(Captures))]
	public void CliRequest_BecomesAValidChatRequest_WithoutLeaksOrAnthropicOnlyFields(string capture)
	{
		var result = Translate(capture);
		var json = JsonNode.Parse(result.Json)!.AsObject();

		AssertValidChatRequest(json);
		Assert.Equal(Model, (string)json["model"]!);
		Assert.True(result.Stream);
		Assert.Equal(32000, (int)json["max_tokens"]!);
		foreach (var forbidden in new[] { "device-placeholder", "session-placeholder", "metadata", "user_id", "cache_control", "$schema", "defer_loading", "x-anthropic-billing-header", "context_management", "output_config", "\"thinking\"", "signature" })
			Assert.DoesNotContain(forbidden, result.Json);
		Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"effort":"high"}"""), json["reasoning"]));
	}

	[Theory]
	[MemberData(nameof(Captures))]
	public void CliTools_BecomeFunctions_WithTheirSchemasIntact(string capture)
	{
		var source = JsonNode.Parse(TranslationFixtures.Cli(capture + ".request.json"))!;
		var json = JsonNode.Parse(Translate(capture).Json)!;

		var expected = source["tools"]!.AsArray().Select(t => (string)t!["name"]!).ToList();
		var actual = json["tools"]!.AsArray().Select(t => (string)t!["function"]!["name"]!).ToList();
		Assert.Equal(expected, actual);
		var bash = json["tools"]!.AsArray().First(t => (string)t!["function"]!["name"]! == "Bash")!["function"]!["parameters"]!;
		Assert.Equal("object", (string)bash["type"]!);
		Assert.NotNull(bash["properties"]!["command"]);
		Assert.Contains("command", bash["required"]!.AsArray().Select(r => (string)r!));
	}

	[Fact]
	public void R2_ThinkingAndToolUse_BecomeAnAssistantToolCall_AndTheToolResultATool_Message()
	{
		var json = JsonNode.Parse(Translate("R2-tool-loop").Json)!.AsObject();
		var messages = json["messages"]!.AsArray();

		Assert.Equal(["system", "user", "system", "assistant", "tool"], messages.Select(m => (string)m!["role"]!));
		var assistant = messages[3]!;
		Assert.Null(assistant["content"]);
		Assert.Equal("call-e1405232-ad24-4202-a44f-8598aefd1bd3", (string)assistant["tool_calls"]![0]!["id"]!);
		Assert.Equal("Bash", (string)assistant["tool_calls"]![0]!["function"]!["name"]!);
		Assert.Equal("call-e1405232-ad24-4202-a44f-8598aefd1bd3", (string)messages[4]!["tool_call_id"]!);
		Assert.Contains("calc.py", (string)messages[4]!["content"]!);
		Assert.Equal(4, messages[1]!["content"]!.AsArray().Count);
	}

	[Fact]
	public void R2_SystemBlocks_AreJoined_WithoutTheBillingHeader()
	{
		var json = JsonNode.Parse(Translate("R2-tool-loop").Json)!;

		var system = (string)json["messages"]![0]!["content"]!;
		Assert.StartsWith("You are a Claude agent", system);
		Assert.Contains("\n\n", system);
	}

	[Fact]
	public void R3_ToolReferenceResult_IsText_AndLaterToolResultsStillPairUp()
	{
		var json = JsonNode.Parse(Translate("R3-tool-reference").Json)!.AsObject();
		var messages = json["messages"]!.AsArray();

		var first = messages.First(m => (string)m!["role"]! == "tool")!;
		Assert.Equal("[tool reference: mcp__spike__secret_word]", (string)first["content"]!);
		Assert.Equal(2, messages.Count(m => (string)m!["role"]! == "tool"));
		Assert.Equal("pineapple-42", (string)messages.Last()!["content"]!);
	}

	[Fact]
	public void R4_ImageInsideTheToolResult_IsMovedToAUserMessage_AsADataUrl()
	{
		var source = JsonNode.Parse(TranslationFixtures.Cli("R4-image-tool-result.request.json"))!;
		var data = (string)source["messages"]!.AsArray().Last()!["content"]![0]!["content"]![0]!["source"]!["data"]!;

		var json = JsonNode.Parse(Translate("R4-image-tool-result").Json)!.AsObject();
		var messages = json["messages"]!.AsArray();

		Assert.Equal("tool", (string)messages[^2]!["role"]!);
		Assert.Equal("user", (string)messages[^1]!["role"]!);
		var parts = messages[^1]!["content"]!.AsArray();
		Assert.StartsWith("[image returned by tool call call-e747133", (string)parts[0]!["text"]!);
		Assert.Equal("data:image/png;base64," + data, (string)parts[1]!["image_url"]!["url"]!);
	}

	[Fact]
	public void EchoReasoning_OnACliRequest_StillProducesAValidChatRequest()
	{
		var request = _translator.Translate(TranslationFixtures.Cli("R2-tool-loop.request.json"), new ApiModelTranslationOptions(Model, EchoReasoning: true));

		var json = JsonNode.Parse(request.Json)!.AsObject();
		AssertValidChatRequest(json);
		Assert.NotNull(json["messages"]![3]!["reasoning"]);
	}

	[Fact]
	public void CliSseCaptures_PassTheGrammarValidator()
	{
		foreach (var file in new[] { "R2-thinking-tool-use", "R4-final-text", "R3-tool-use" })
		{
			var events = new AnthropicSseValidator().ValidateText(TranslationFixtures.Cli(file + ".response.sse"));
			Assert.Equal("message_stop", events[^1].Type);
		}
	}
}
