using System.Text.Json.Nodes;
using TessynDesktop.Services.ApiModels.Translation;

namespace TessynDesktop.Tests.ApiModels.Translation;

/// <summary>Non-streaming OpenAI responses (spec 2.1, 2.2, 2.4, 2.5) against the recorded bodies C1-C10.</summary>
[Trait("TC", "AM.54")]
[Trait("TC", "AM.55")]
[Trait("TC", "AM.56")]
[Trait("TC", "AM.59")]
public class ResponseTranslatorTests
{
	private readonly OpenAiToAnthropicResponseTranslator _translator = new();

	private static ApiModelTranslationOptions Options(bool echo = false) => new("fallback/model", EchoReasoning: echo);

	public static IEnumerable<object[]> Bodies() => TranslationFixtures.SuccessfulNonStreamCases();

	[Theory]
	[MemberData(nameof(Bodies))]
	public void Body_BecomesAnAnthropicMessage_ThatMatchesTheSource(string name)
	{
		var body = TranslationFixtures.OpenAi(name + ".nostream.response.json");
		var source = JsonNode.Parse(body.TrimStart())!;
		var choice = source["choices"]![0]!;
		var message = choice["message"]!;

		var result = _translator.Translate(body, Options());
		var json = JsonNode.Parse(result.Body)!;

		Assert.Equal(200, result.Status);
		Assert.Equal("message", (string)json["type"]!);
		Assert.Equal("assistant", (string)json["role"]!);
		Assert.Equal("msg_" + ((string)source["id"]!)["gen-".Length..], (string)json["id"]!);
		Assert.Equal((string)source["model"]!, (string)json["model"]!);
		Assert.Null(json["stop_sequence"]);

		var content = json["content"]!.AsArray();
		var kinds = content.Select(b => (string)b!["type"]!).ToList();
		var expectedKinds = new List<string>();
		var reasoning = (string?)message["reasoning"];
		var text = (string?)message["content"];
		var calls = message["tool_calls"]?.AsArray() ?? [];
		if (!string.IsNullOrEmpty(reasoning))
			expectedKinds.Add("thinking");
		if (!string.IsNullOrEmpty(text))
			expectedKinds.Add("text");
		expectedKinds.AddRange(calls.Select(_ => "tool_use"));
		Assert.Equal(expectedKinds, kinds);

		if (!string.IsNullOrEmpty(reasoning))
		{
			Assert.Equal(reasoning, (string)content[0]!["thinking"]!);
			Assert.Equal(string.Empty, (string)content[0]!["signature"]!);
		}

		if (!string.IsNullOrEmpty(text))
			Assert.Equal(text, (string)content.Single(b => (string)b!["type"]! == "text")!["text"]!);

		var toolBlocks = content.Where(b => (string)b!["type"]! == "tool_use").ToList();
		for (var i = 0; i < calls.Count; i++)
		{
			Assert.Equal((string)calls[i]!["id"]!, (string)toolBlocks[i]!["id"]!);
			Assert.Equal((string)calls[i]!["function"]!["name"]!, (string)toolBlocks[i]!["name"]!);
			Assert.True(JsonNode.DeepEquals(JsonNode.Parse((string)calls[i]!["function"]!["arguments"]!), toolBlocks[i]!["input"]));
		}
	}

	[Theory]
	[MemberData(nameof(Bodies))]
	public void Body_StopReasonAndUsage_AreMapped(string name)
	{
		var body = TranslationFixtures.OpenAi(name + ".nostream.response.json");
		var source = JsonNode.Parse(body.TrimStart())!;
		var finish = (string)source["choices"]![0]!["finish_reason"]!;
		var hasTools = source["choices"]![0]!["message"]!["tool_calls"]?.AsArray().Count > 0;

		var result = _translator.Translate(body, Options());
		var json = JsonNode.Parse(result.Body)!;

		var expected = finish switch { "length" => "max_tokens", "tool_calls" => "tool_use", _ => hasTools ? "tool_use" : "end_turn" };
		Assert.Equal(expected, (string)json["stop_reason"]!);
		Assert.Equal(expected, result.StopReason);
		var usage = source["usage"]!;
		var cached = (int?)usage["prompt_tokens_details"]?["cached_tokens"] ?? 0;
		var written = (int?)usage["prompt_tokens_details"]?["cache_write_tokens"] ?? 0;
		Assert.Equal((int)usage["prompt_tokens"]! - cached - written, (int)json["usage"]!["input_tokens"]!);
		Assert.Equal((int)usage["completion_tokens"]!, (int)json["usage"]!["output_tokens"]!);
		Assert.Equal(cached, (int)json["usage"]!["cache_read_input_tokens"]!);
		Assert.Equal(written, (int)json["usage"]!["cache_creation_input_tokens"]!);
		Assert.Null(json["usage"]!["cost"]);
		Assert.NotNull(result.Usage);
	}

	[Fact]
	public void BodyWithLeadingWhitespace_IsAccepted_C9f()
	{
		var body = TranslationFixtures.OpenAi("C9f-tool-result-without-call.nostream.response.json");
		Assert.True(char.IsWhiteSpace(body[0]));

		var result = _translator.Translate(body, Options());

		Assert.Equal(200, result.Status);
		Assert.Equal("message", (string)JsonNode.Parse(result.Body)!["type"]!);
	}

	[Fact]
	public void C7_FinishLength_IsThinkingOnly_WithMaxTokens_AndAWarning()
	{
		var result = _translator.Translate(TranslationFixtures.OpenAi("C7-finish-length.nostream.response.json"), Options());

		var json = JsonNode.Parse(result.Body)!;
		Assert.Equal(["thinking"], json["content"]!.AsArray().Select(b => (string)b!["type"]!));
		Assert.Equal("max_tokens", (string)json["stop_reason"]!);
		Assert.Contains(result.Warnings, w => w.Contains("reasoning"));
	}

	[Fact]
	public void C2_TextBeforeToolCall_IsKept()
	{
		var result = _translator.Translate(TranslationFixtures.OpenAi("C2-one-tool-call.nostream.response.json"), Options());

		var content = JsonNode.Parse(result.Body)!["content"]!.AsArray();
		Assert.Equal("I'll check that for you.\n\n", (string)content[0]!["text"]!);
		Assert.Equal("chatcmpl-tool-b624b03818ff5a0e", (string)content[1]!["id"]!);
		Assert.Equal("Paris", (string)content[1]!["input"]!["city"]!);
	}

	[Fact]
	public void C5a_Reasoning_WithEcho_CarriesTheDetailsInTheSignature()
	{
		var body = TranslationFixtures.OpenAi("C5a-reasoning-object-high.nostream.response.json");
		var source = JsonNode.Parse(body.TrimStart())!["choices"]![0]!["message"]!;

		var json = JsonNode.Parse(_translator.Translate(body, Options(echo: true)).Body)!;

		var thinking = json["content"]![0]!;
		var signature = (string)thinking["signature"]!;
		Assert.StartsWith("tg1:", signature);
		Assert.True(JsonNode.DeepEquals(source["reasoning_details"], new ReasoningSignatureCodec().Decode(signature)));
	}

	private string Body(string messageJson, string finish = "stop", string extra = "") =>
		"{\"id\":\"gen-9-zz\",\"model\":\"m/x\",\"choices\":[{\"index\":0,\"finish_reason\":\"" + finish + "\",\"message\":{" + messageJson + "}}]" + extra + "}";

	[Fact]
	public void RefusalWithoutContent_BecomesATextBlock_WithRefusalStopReason()
	{
		var result = _translator.Translate(Body("\"role\":\"assistant\",\"content\":null,\"refusal\":\"I can't help with that.\""), Options());

		var json = JsonNode.Parse(result.Body)!;
		Assert.Equal("I can't help with that.", (string)json["content"]![0]!["text"]!);
		Assert.Equal("refusal", (string)json["stop_reason"]!);
	}

	[Fact]
	public void ContentPartsArray_IsConcatenated()
	{
		var result = _translator.Translate(Body("\"role\":\"assistant\",\"content\":[{\"type\":\"text\",\"text\":\"a\"},{\"type\":\"text\",\"text\":\"b\"}]"), Options());

		Assert.Equal("ab", (string)JsonNode.Parse(result.Body)!["content"]![0]!["text"]!);
	}

	[Fact]
	public void ToolCallArguments_EmptyAreAnEmptyObject_InvalidAreSurfacedUnderAMarkerKey()
	{
		string Call(string args) => Body("\"role\":\"assistant\",\"content\":null,\"tool_calls\":[{\"id\":\"c1\",\"type\":\"function\",\"function\":{\"name\":\"t\",\"arguments\":" + JsonValue.Create(args)!.ToJsonString() + "}}]", "tool_calls");

		Assert.Empty(JsonNode.Parse(_translator.Translate(Call(""), Options()).Body)!["content"]![0]!["input"]!.AsObject());
		Assert.Empty(JsonNode.Parse(_translator.Translate(Call("  \n"), Options()).Body)!["content"]![0]!["input"]!.AsObject());
		var broken = JsonNode.Parse(_translator.Translate(Call("{\"a\":"), Options()).Body)!["content"]![0]!["input"]!;
		Assert.Equal("{\"a\":", (string)broken["__invalid_arguments"]!);
	}

	[Fact]
	public void ToolCallWithoutId_GetsASynthesisedOne()
	{
		var result = _translator.Translate(Body("\"role\":\"assistant\",\"content\":\"\",\"tool_calls\":[{\"type\":\"function\",\"function\":{\"name\":\"t\",\"arguments\":\"{}\"}}]", "tool_calls"), Options());

		Assert.StartsWith("toolu_", (string)JsonNode.Parse(result.Body)!["content"]![0]!["id"]!);
	}

	[Fact]
	public void StopWithToolCalls_IsToolUse()
	{
		var result = _translator.Translate(Body("\"role\":\"assistant\",\"content\":null,\"tool_calls\":[{\"id\":\"c1\",\"function\":{\"name\":\"t\",\"arguments\":\"{}\"}}]"), Options());

		Assert.Equal("tool_use", result.StopReason);
	}

	[Fact]
	public void MissingUsage_IsZeros_AndMissingModelFallsBackToTheProviderModel()
	{
		var result = _translator.Translate("""{"id":"x","choices":[{"finish_reason":"stop","message":{"content":"hi"}}]}""", Options());

		var json = JsonNode.Parse(result.Body)!;
		Assert.Equal(0, (int)json["usage"]!["input_tokens"]!);
		Assert.Equal("fallback/model", (string)json["model"]!);
		Assert.Equal("msg_x", (string)json["id"]!);
	}

	[Fact]
	public void ErrorObjectInsideA200_BecomesAnAnthropicError()
	{
		var result = _translator.Translate("""{"error":{"message":"Provider disconnected","code":502}}""", Options());

		Assert.Equal(502, result.Status);
		Assert.Equal("api_error", (string)JsonNode.Parse(result.Body)!["error"]!["type"]!);
	}

	[Fact]
	public void ChoiceLevelError_BecomesAnAnthropicError()
	{
		var result = _translator.Translate("""{"choices":[{"finish_reason":"error","error":{"message":"slow down","code":429},"message":{"content":"par"}}]}""", Options());

		Assert.Equal(429, result.Status);
		Assert.Equal("rate_limit_error", (string)JsonNode.Parse(result.Body)!["error"]!["type"]!);
	}

	[Fact]
	public void GarbageBody_IsA502()
	{
		var result = _translator.Translate("<html>nope</html>", Options());

		Assert.Equal(502, result.Status);
		Assert.Equal("api_error", (string)JsonNode.Parse(result.Body)!["error"]!["type"]!);
	}
}
