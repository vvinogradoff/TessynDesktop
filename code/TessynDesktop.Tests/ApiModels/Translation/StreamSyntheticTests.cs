using System.Text.Json.Nodes;
using TessynDesktop.Services.ApiModels.Translation;
using static TessynDesktop.Tests.ApiModels.Translation.StreamHarness;

namespace TessynDesktop.Tests.ApiModels.Translation;

/// <summary>What was not recorded: interleaving, errors, truncation, odd framing (spec 2.3 items 4, 5, 8, 9).</summary>
[Trait("TC", "AM.54")]
[Trait("TC", "AM.55")]
[Trait("TC", "AM.56")]
[Trait("TC", "AM.57")]
[Trait("TC", "AM.59")]
public class StreamSyntheticTests
{
	private static string Finish(string reason = "tool_calls") =>
		Chunk(new JsonObject { ["content"] = "" }.ToJsonString(), reason) + Chunk(new JsonObject { ["content"] = "" }.ToJsonString(), reason, Usage(100, 20)) + Done;

	[Fact]
	public void InterleavedToolFragments_AreBufferedPerIndex_AndEachInputIsWhole()
	{
		var sse = ToolChunk(0, "call_a", "get_weather", "")
			+ ToolChunk(1, "call_b", "get_time", "")
			+ ToolChunk(0, null, null, "{\"city\": ")
			+ ToolChunk(1, null, null, "{\"city\":")
			+ ToolChunk(0, null, null, "\"Paris\"}")
			+ ToolChunk(1, null, null, " \"Rome\"}")
			+ Finish();

		var events = Validated(Run(sse));
		var tools = ToolUses(events);

		Assert.Equal(["call_a", "call_b"], tools.Select(t => t.Id));
		Assert.Equal("Paris", (string)tools[0].Input!["city"]!);
		Assert.Equal("Rome", (string)tools[1].Input!["city"]!);
		Assert.Equal(["tool_use", "tool_use"], events.Where(e => e.Type == "content_block_start").Select(e => (string)e.Block["type"]!));
	}

	[Fact]
	public void InterleavedToolFragments_WorkWithAnyChunking()
	{
		var sse = ToolChunk(0, "call_a", "a", "") + ToolChunk(1, "call_b", "b", "{\"x\":") + ToolChunk(0, null, null, "{\"y\":1}")
			+ ToolChunk(1, null, null, "2}") + Finish();

		var whole = Run(sse);
		foreach (var size in new[] { 1, 3, 11 })
			Assert.Equal(whole, Run(sse, chunkSize: size));
		var tools = ToolUses(Validated(whole));
		Assert.Equal(1, (int)tools[0].Input!["y"]!);
		Assert.Equal(2, (int)tools[1].Input!["x"]!);
	}

	[Fact]
	public void SequentialToolCalls_StreamTheFirstOneLive()
	{
		var sse = ToolChunk(0, "call_a", "a", "") + ToolChunk(0, null, null, "{\"k\":")
			+ ToolChunk(0, null, null, "1}") + ToolChunk(1, "call_b", "b", "{\"k\":2}") + Finish();
		var translator = new OpenAiToAnthropicStreamTranslator(Options());

		var firstThree = Run(translator, ToolChunk(0, "call_a", "a", "") + ToolChunk(0, null, null, "{\"k\":"), complete: false);

		Assert.Equal(["message_start", "content_block_start", "content_block_delta"], firstThree.Select(f => f.Split('\n')[0][7..]));
		Assert.Equal(2, ToolUses(Validated(Run(sse))).Count);
	}

	[Fact]
	public void ToolWithoutArguments_GetsEmptyObjectInput()
	{
		var sse = ToolChunk(0, "call_a", "no_args", "") + Finish();

		var tools = ToolUses(Validated(Run(sse)));

		Assert.Equal("{}", tools[0].Input!.ToJsonString());
	}

	[Fact]
	public void ToolWithoutId_GetsASynthesisedToolId()
	{
		var sse = ToolChunk(0, null, "t", "{}") + Finish();

		var tools = ToolUses(Validated(Run(sse)));

		Assert.StartsWith("toolu_", tools[0].Id);
	}

	[Fact]
	public void TextThenToolsThenFinishStop_MapsToToolUse()
	{
		var sse = TextChunk("Let me check.\n\n") + ToolChunk(0, "c1", "a", "{}") + Finish("stop");

		var events = Validated(Run(sse));

		Assert.Equal("tool_use", (string)events.Single(e => e.Type == "message_delta").Delta["stop_reason"]!);
		Assert.Equal(["text", "tool_use"], events.Where(e => e.Type == "content_block_start").Select(e => (string)e.Block["type"]!));
	}

	[Fact]
	public void ReasoningAfterText_OpensAFreshThinkingBlock()
	{
		var sse = ReasoningChunk("a") + TextChunk("b") + ReasoningChunk("c") + TextChunk("d") + Finish("stop");

		var events = Validated(Run(sse));

		Assert.Equal(["thinking", "text", "thinking", "text"], events.Where(e => e.Type == "content_block_start").Select(e => (string)e.Block["type"]!));
		Assert.Equal("ac", Joined(events, "thinking_delta", "thinking"));
		Assert.Equal("bd", Joined(events, "text_delta", "text"));
	}

	[Fact]
	public void ReasoningDetailsOnly_AndReasoningContent_AreFallbacks()
	{
		var details = Chunk(new JsonObject
		{
			["reasoning_details"] = new JsonArray(new JsonObject { ["type"] = "reasoning.text", ["text"] = "from-details", ["index"] = 0 }),
		}.ToJsonString());
		var content = Chunk(new JsonObject { ["reasoning_content"] = "-from-content" }.ToJsonString());

		var events = Validated(Run(details + content + Finish("stop")));

		Assert.Equal("from-details-from-content", Joined(events, "thinking_delta", "thinking"));
	}

	[Fact]
	public void EmptyStringContent_IsNotContent()
	{
		var events = Validated(Run(TextChunk("") + TextChunk("hi") + TextChunk("") + Finish("stop")));

		Assert.Equal("hi", Joined(events, "text_delta", "text"));
		Assert.Single(events, e => e.Type == "content_block_start");
	}

	[Fact]
	public void FinishWithoutUsage_ThenDone_EmitsZeroUsage()
	{
		var sse = TextChunk("hi") + Chunk(null, "stop") + Done;

		var events = Validated(Run(sse));

		var usage = events.Single(e => e.Type == "message_delta").Data["usage"]!;
		Assert.Equal(0, (int)usage["input_tokens"]!);
		Assert.Equal(0, (int)usage["output_tokens"]!);
	}

	[Fact]
	public void FinishAndUsageInOneChunk_EmitsOnce()
	{
		var sse = TextChunk("hi") + Chunk(null, "stop", Usage(10, 3)) + Done;

		var events = Validated(Run(sse));

		Assert.Equal(1, events.Count(e => e.Type == "message_stop"));
		Assert.Equal(3, (int)events.Single(e => e.Type == "message_delta").Data["usage"]!["output_tokens"]!);
	}

	[Fact]
	public void UsageOnAChunkWithoutChoices_IsUsed()
	{
		var usageOnly = "data: " + new JsonObject { ["id"] = "gen-1-abc", ["choices"] = new JsonArray(), ["usage"] = JsonNode.Parse(Usage(7, 5, cached: 2)) }.ToJsonString() + "\n\n";
		var sse = TextChunk("hi") + Chunk(null, "stop") + usageOnly + Done;

		var usage = Validated(Run(sse)).Single(e => e.Type == "message_delta").Data["usage"]!;

		Assert.Equal(5, (int)usage["input_tokens"]!);
		Assert.Equal(2, (int)usage["cache_read_input_tokens"]!);
	}

	[Fact]
	public void LengthFinish_MapsToMaxTokens_AndContentFilterToRefusal()
	{
		Assert.Equal("max_tokens", (string)Validated(Run(TextChunk("x") + Finish("length"))).Single(e => e.Type == "message_delta").Delta["stop_reason"]!);
		Assert.Equal("refusal", (string)Validated(Run(TextChunk("x") + Finish("content_filter"))).Single(e => e.Type == "message_delta").Delta["stop_reason"]!);
	}

	[Fact]
	public void CommentLines_AreIgnored_UnlessPingsAreOn_AndNeverComeBeforeMessageStart()
	{
		var sse = ": OPENROUTER PROCESSING\n\n" + TextChunk("a") + ": OPENROUTER PROCESSING\n\n" + TextChunk("b") + Finish("stop");

		var plain = Validated(Run(sse));
		var pinged = Validated(Run(sse, Options(pings: true)));

		Assert.DoesNotContain(plain, e => e.Type == "ping");
		Assert.Equal(1, pinged.Count(e => e.Type == "ping"));
		Assert.Equal("message_start", pinged[0].Type);
	}

	[Fact]
	public void MidStreamErrorChunk_ClosesTheBlock_AndEndsWithAnErrorEvent()
	{
		var error = "data: {\"error\":{\"message\":\"Provider disconnected\",\"code\":502}}\n\n";

		var events = Validated(Run(TextChunk("partial") + error + TextChunk("ignored") + Done));

		Assert.Equal(["message_start", "content_block_start", "content_block_delta", "content_block_stop", "error"], Types(events));
		Assert.Equal("api_error", (string)events[^1].Data["error"]!["type"]!);
		Assert.Equal("Provider disconnected", (string)events[^1].Data["error"]!["message"]!);
	}

	[Fact]
	public void ChoiceLevelError_WithFinishReasonError_IsAnErrorEvent_MappedByCode()
	{
		var chunk = "data: {\"id\":\"gen-1-x\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"\"},\"finish_reason\":\"error\",\"error\":{\"message\":\"slow down\",\"code\":429}}]}\n\n";

		var events = Validated(Run(TextChunk("partial") + chunk));

		Assert.Equal("error", events[^1].Type);
		Assert.Equal("rate_limit_error", (string)events[^1].Data["error"]!["type"]!);
		Assert.DoesNotContain(events, e => e.Type == "message_stop");
	}

	[Fact]
	public void ErrorBeforeAnyContent_IsTheOnlyEvent()
	{
		var events = Validated(Run("data: {\"error\":{\"message\":\"no capacity\",\"code\":503}}\n\n"));

		Assert.Equal(["error"], Types(events));
		Assert.Equal("overloaded_error", (string)events[0].Data["error"]!["type"]!);
	}

	[Fact]
	public void ErrorWithStringCode_IsMapped()
	{
		var events = Validated(Run("data: {\"error\":{\"message\":\"boom\",\"code\":\"server_error\"}}\n\n"));

		Assert.Equal("api_error", (string)events[0].Data["error"]!["type"]!);
	}

	[Fact]
	public void ErrorMidToolCall_ClosesTheOpenToolBlock()
	{
		var events = Validated(Run(ToolChunk(0, "c", "a", "{\"x\":") + "data: {\"error\":{\"message\":\"cut\",\"code\":500}}\n\n"));

		Assert.Equal("content_block_stop", events[^2].Type);
		Assert.Equal("error", events[^1].Type);
	}

	[Fact]
	public void TruncatedStream_WithoutFinishReason_IsAnError_NotAFakeEndTurn()
	{
		var events = Validated(Run(TextChunk("partial"), chunkSize: 1000));

		Assert.Equal("error", events[^1].Type);
		Assert.Equal("upstream stream ended unexpectedly", (string)events[^1].Data["error"]!["message"]!);
		Assert.DoesNotContain(events, e => e.Type == "message_stop");
		Assert.Equal("content_block_stop", events[^2].Type);
	}

	[Fact]
	public void TruncatedMidLine_IsAnError()
	{
		var half = TextChunk("hello")[..^15];

		var events = Validated(Run(TextChunk("x") + half));

		Assert.Equal("error", events[^1].Type);
	}

	[Fact]
	public void OnlyDone_IsAnError()
	{
		var events = Validated(Run(Done));

		Assert.Equal(["error"], Types(events));
	}

	[Fact]
	public void EmptyBody_IsAnError()
	{
		Assert.Equal(["error"], Types(Validated(Run(""))));
	}

	[Fact]
	public void FinishWithoutDone_IsCompletedAtEndOfInput()
	{
		var sse = TextChunk("hi") + Chunk(null, "stop");

		var events = Validated(Run(sse));

		Assert.Equal("message_stop", events[^1].Type);
	}

	[Fact]
	public void InputAfterTheTerminalEvent_IsIgnored()
	{
		var translator = new OpenAiToAnthropicStreamTranslator(Options());
		Run(translator, TextChunk("hi") + Finish("stop"));

		Assert.True(translator.IsFinished);
		Assert.Empty(translator.Feed(TextChunk("late")));
		Assert.Empty(translator.Complete());
	}

	[Fact]
	public void CrLfLineEndings_AreAccepted()
	{
		var sse = (TextChunk("hi") + Finish("stop")).Replace("\n", "\r\n");

		Assert.Equal("hi", Joined(Validated(Run(sse, chunkSize: 5)), "text_delta", "text"));
	}

	[Fact]
	public void MultiByteCharactersSplitAcrossByteChunks_AreKept()
	{
		var sse = TextChunk("héllo 世界 \U0001F600") + Finish("stop");

		var events = Validated(RunBytes(sse, 1));

		Assert.Equal("héllo 世界 \U0001F600", Joined(events, "text_delta", "text"));
	}

	[Fact]
	public void NonDataFieldsAndGarbageChunks_AreIgnored()
	{
		var sse = "event: message\n" + TextChunk("a") + "data: {not json\n\n" + "id: 7\n\n" + TextChunk("b") + Finish("stop");
		var translator = new OpenAiToAnthropicStreamTranslator(Options());

		var events = Validated(Run(translator, sse));

		Assert.Equal("ab", Joined(events, "text_delta", "text"));
		Assert.Single(translator.Warnings);
	}

	[Fact]
	public void TranslatorExposesFinalUsageAndStopReason()
	{
		var translator = new OpenAiToAnthropicStreamTranslator(Options());
		Run(translator, TextChunk("hi") + Chunk(null, "stop", Usage(50, 9, cached: 10)));

		Assert.Equal("end_turn", translator.StopReason);
		Assert.Equal(new ApiModelUsage(40, 9, 10, 0, 0), translator.Usage);
	}

	[Fact]
	public void LargeToolArguments_SplitInManyFragments_ReassembleExactly()
	{
		var value = new string('x', 5000) + "\"quoted\"\\ é";
		var json = new JsonObject { ["v"] = value }.ToJsonString();
		var sse = ToolChunk(0, "c", "t", "");
		for (var i = 0; i < json.Length; i += 37)
			sse += ToolChunk(0, null, null, json[i..Math.Min(json.Length, i + 37)]);
		sse += Finish();

		var tools = ToolUses(Validated(Run(sse)));

		Assert.Equal(value, (string)tools[0].Input!["v"]!);
	}
}
