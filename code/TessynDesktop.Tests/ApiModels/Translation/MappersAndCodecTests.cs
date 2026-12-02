using System.Text.Json.Nodes;
using TessynDesktop.Services.ApiModels.Translation;

namespace TessynDesktop.Tests.ApiModels.Translation;

/// <summary>The small pure helpers: stop reasons, usage, the reasoning signature, and the test-side SSE validator itself.</summary>
[Trait("TC", "AM.55")]
[Trait("TC", "AM.56")]
[Trait("TC", "AM.58")]
public class MappersAndCodecTests
{
	[Theory]
	[InlineData("stop", false, "end_turn")]
	[InlineData("tool_calls", true, "tool_use")]
	[InlineData("tool_calls", false, "tool_use")]
	[InlineData("function_call", false, "tool_use")]
	[InlineData("length", false, "max_tokens")]
	[InlineData("length", true, "max_tokens")]
	[InlineData("content_filter", false, "refusal")]
	[InlineData("stop", true, "tool_use")]
	[InlineData(null, true, "tool_use")]
	[InlineData(null, false, "end_turn")]
	[InlineData("weird", false, "end_turn")]
	public void StopReasons(string? finish, bool hasToolCalls, string expected)
	{
		Assert.Equal(expected, new OpenAiStopReasonMapper().Map(finish, hasToolCalls));
	}

	[Fact]
	public void Usage_SubtractsCacheFromInput_AndKeepsOutputWhole()
	{
		var usage = new OpenAiUsageMapper().Map(JsonNode.Parse("""
			{"prompt_tokens":100,"completion_tokens":30,"cost":0.5,
			 "prompt_tokens_details":{"cached_tokens":60,"cache_write_tokens":10},
			 "completion_tokens_details":{"reasoning_tokens":25}}
			"""));

		Assert.Equal(new ApiModelUsage(30, 30, 60, 10, 25), usage);
	}

	[Fact]
	public void Usage_MissingOrNullFields_AreZero()
	{
		var mapper = new OpenAiUsageMapper();

		Assert.Equal(new ApiModelUsage(0, 0, 0, 0, 0), mapper.Map(null));
		Assert.Equal(new ApiModelUsage(5, 1, 0, 0, 0),mapper.Map(JsonNode.Parse("""{"prompt_tokens":5,"completion_tokens":1,"prompt_tokens_details":null}""")));
	}

	[Fact]
	public void Usage_NeverGoesNegative()
	{
		var usage = new OpenAiUsageMapper().Map(JsonNode.Parse("""{"prompt_tokens":5,"completion_tokens":1,"prompt_tokens_details":{"cached_tokens":9}}"""));

		Assert.Equal(0, usage.InputTokens);
	}

	[Fact]
	public void Signature_RoundTripsReasoningDetails()
	{
		var codec = new ReasoningSignatureCodec();
		var details = JsonNode.Parse("""[{"type":"reasoning.text","text":"hé \"q\"","format":"unknown","index":0},{"type":"reasoning.encrypted","data":"xyz+/=="}]""")!.AsArray();

		var signature = codec.Encode(details);

		Assert.StartsWith("tg1:", signature);
		Assert.DoesNotContain('=', signature);
		Assert.DoesNotContain('+', signature);
		Assert.True(JsonNode.DeepEquals(details, codec.Decode(signature)));
	}

	[Fact]
	public void Signature_OfNothing_IsAnEmptyArray()
	{
		var codec = new ReasoningSignatureCodec();

		Assert.Empty(codec.Decode(codec.Encode(null))!);
	}

	[Fact]
	public void Signature_OverTheCap_BecomesAHash_ThatDoesNotDecode()
	{
		var codec = new ReasoningSignatureCodec();
		var details = new JsonArray(new JsonObject { ["type"] = "reasoning.text", ["text"] = new string('x', 20_000) });

		var signature = codec.Encode(details);

		Assert.Equal(4 + 64, signature.Length);
		Assert.Null(codec.Decode(signature));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("EqQBCkYIARgC")]
	[InlineData("tg1:!!!notbase64")]
	[InlineData("tg1:e30")]
	public void Signature_NotOursOrMalformed_DecodesToNull(string? signature)
	{
		Assert.Null(new ReasoningSignatureCodec().Decode(signature));
	}

	// ---- the validator must itself reject broken streams, or the "every stream is valid" tests mean nothing ----

	private static string Frame(string type, string json = "") => $"event: {type}\ndata: {{\"type\":\"{type}\"{json}}}\n\n";

	private static readonly string Start = Frame("message_start", ",\"message\":{\"role\":\"assistant\",\"content\":[]}");

	private static string BlockStart(int index, string type = "text") => Frame("content_block_start", $",\"index\":{index},\"content_block\":{{\"type\":\"{type}\"}}");

	private static string Stop(int index) => Frame("content_block_stop", $",\"index\":{index}");

	private static readonly string Delta = Frame("message_delta", ",\"delta\":{\"stop_reason\":\"end_turn\"}");

	private static readonly string End = Frame("message_stop");

	[Fact]
	public void Validator_AcceptsAMinimalStream()
	{
		new AnthropicSseValidator().Validate([Start, BlockStart(0), Stop(0), Delta, End]);
	}

	public static IEnumerable<object[]> BrokenStreams()
	{
		yield return [new[] { BlockStart(0), Stop(0), Delta, End }];
		yield return [new[] { Start, BlockStart(1), Stop(1), Delta, End }];
		yield return [new[] { Start, BlockStart(0), BlockStart(1), Stop(1), Stop(0), Delta, End }];
		yield return [new[] { Start, BlockStart(0), Delta, End }];
		yield return [new[] { Start, BlockStart(0), Stop(0), End }];
		yield return [new[] { Start, BlockStart(0), Stop(0), Delta, Delta, End }];
		yield return [new[] { Start, BlockStart(0), Stop(0), Delta, End, Stop(0) }];
		yield return [new[] { Start, BlockStart(0), Stop(0), Delta }];
		yield return [new[] { Start, Frame("content_block_delta", ",\"index\":0,\"delta\":{\"type\":\"text_delta\"}"), Delta, End }];
		yield return [new[] { Start, BlockStart(0, "tool_use"), Frame("content_block_delta", ",\"index\":0,\"delta\":{\"type\":\"text_delta\"}"), Stop(0), Delta, End }];
		yield return [new[] { Start, "event: message_stop\ndata: {\"type\":\"message_delta\"}\n\n" }];
		yield return [new[] { Start, "data: {\"type\":\"message_delta\"}\n\n" }];
		yield return [new[] { Start, "event: ping\ndata: {\"type\":\"ping\"}\n" }];
		yield return [new[] { Start, Start, Delta, End }];
	}

	[Theory]
	[MemberData(nameof(BrokenStreams))]
	public void Validator_RejectsBrokenStreams(string[] frames)
	{
		Assert.Throws<InvalidOperationException>(() => new AnthropicSseValidator().Validate(frames));
	}

	[Fact]
	public void Validator_AcceptsPingsAndATerminalErrorAfterStart()
	{
		new AnthropicSseValidator().Validate([Start, Frame("ping"), BlockStart(0), Stop(0), Frame("error", ",\"error\":{\"type\":\"api_error\",\"message\":\"x\"}")]);
	}
}
