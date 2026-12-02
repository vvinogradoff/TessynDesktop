using System.Text.Json.Nodes;
using TessynDesktop.Services.ApiModels.Translation;
using static TessynDesktop.Tests.ApiModels.Translation.StreamHarness;

namespace TessynDesktop.Tests.ApiModels.Translation;

/// <summary>Every recorded OpenAI stream (spec 2.3, 2.4, 2.5) goes through the translator; the result is checked against the source.</summary>
[Trait("TC", "AM.54")]
[Trait("TC", "AM.55")]
[Trait("TC", "AM.56")]
[Trait("TC", "AM.58")]
public class StreamFixtureTests
{
	public static IEnumerable<object[]> Streams() => TranslationFixtures.StreamCases().Where(c => TranslationFixtures.Status((string)c[0] + ".stream") == 200);

	private sealed record SourceTool(string Id, string Name, string Args);

	/// <summary>What the upstream stream says, read independently of the translator.</summary>
	private sealed class Source
	{
		public string Text = "";
		public string Reasoning = "";
		public string? FinishReason;
		public JsonNode? Usage;
		public List<SourceTool> Tools = [];
		public int Comments;
		public int FinishChunks;
	}

	private static Source ReadSource(string sse)
	{
		var source = new Source();
		var tools = new SortedDictionary<int, (string Id, string Name, string Args)>();
		foreach (var line in sse.Replace("\r\n", "\n").Split('\n'))
		{
			if (line.StartsWith(':'))
				source.Comments++;
			if (!line.StartsWith("data: ") || line == "data: [DONE]")
				continue;

			var chunk = JsonNode.Parse(line[6..])!;
			var choice = chunk["choices"]?.AsArray().FirstOrDefault();
			var delta = choice?["delta"];
			source.Text += (string?)delta?["content"] ?? "";
			source.Reasoning += (string?)delta?["reasoning"] ?? "";
			if (choice?["finish_reason"] is JsonValue finish)
			{
				source.FinishReason ??= (string?)finish;
				source.FinishChunks++;
			}

			source.Usage = chunk["usage"] ?? source.Usage;
			foreach (var call in delta?["tool_calls"]?.AsArray() ?? [])
			{
				var index = (int)call!["index"]!;
				tools.TryGetValue(index, out var current);
				tools[index] = (
					(string?)call["id"] ?? current.Id,
					(string?)call["function"]?["name"] ?? current.Name,
					current.Args + ((string?)call["function"]?["arguments"] ?? ""));
			}
		}

		source.Tools = tools.Values.Select(t => new SourceTool(t.Id, t.Name, t.Args)).ToList();
		return source;
	}

	[Theory]
	[MemberData(nameof(Streams))]
	public void Stream_IsValidAnthropicSse_AndMatchesTheSource(string name)
	{
		var sse = TranslationFixtures.OpenAi(name + ".stream.response.sse");
		var source = ReadSource(sse);

		var events = Validated(Run(sse));

		Assert.Equal("message_start", events[0].Type);
		Assert.Equal("message_stop", events[^1].Type);
		Assert.Single(events, e => e.Type == "message_delta");
		Assert.Single(events, e => e.Type == "message_stop");
		Assert.Equal(source.Text, Joined(events, "text_delta", "text"));
		Assert.Equal(source.Reasoning, Joined(events, "thinking_delta", "thinking"));

		var tools = ToolUses(events);
		Assert.Equal(source.Tools.Count, tools.Count);
		for (var i = 0; i < tools.Count; i++)
		{
			Assert.Equal(source.Tools[i].Id, tools[i].Id);
			Assert.Equal(source.Tools[i].Name, tools[i].Name);
			var expected = string.IsNullOrWhiteSpace(source.Tools[i].Args) ? "{}" : source.Tools[i].Args;
			Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), tools[i].Input), $"tool {i} input");
		}
	}

	[Theory]
	[MemberData(nameof(Streams))]
	public void Stream_BlockOrder_IsThinkingThenTextThenTools(string name)
	{
		var sse = TranslationFixtures.OpenAi(name + ".stream.response.sse");
		var source = ReadSource(sse);

		var events = Validated(Run(sse));
		var kinds = events.Where(e => e.Type == "content_block_start").Select(e => (string)e.Block["type"]!).ToList();

		var expected = new List<string>();
		if (source.Reasoning.Length > 0)
			expected.Add("thinking");
		if (source.Text.Length > 0)
			expected.Add("text");
		expected.AddRange(source.Tools.Select(_ => "tool_use"));
		Assert.Equal(expected, kinds);
		Assert.Equal(Enumerable.Range(0, kinds.Count), events.Where(e => e.Type == "content_block_start").Select(e => e.Index));
	}

	[Theory]
	[MemberData(nameof(Streams))]
	public void Stream_StopReasonAndUsage_AreMapped(string name)
	{
		var sse = TranslationFixtures.OpenAi(name + ".stream.response.sse");
		var source = ReadSource(sse);
		var delta = Validated(Run(sse)).Single(e => e.Type == "message_delta");

		var expectedReason = source.FinishReason switch
		{
			"tool_calls" => "tool_use",
			"length" => "max_tokens",
			_ => source.Tools.Count > 0 ? "tool_use" : "end_turn",
		};
		Assert.Equal(expectedReason, (string)delta.Delta["stop_reason"]!);
		Assert.Null(delta.Delta["stop_sequence"]);

		var usage = delta.Data["usage"]!;
		var upstream = source.Usage!;
		var cached = (int?)upstream["prompt_tokens_details"]?["cached_tokens"] ?? 0;
		var written = (int?)upstream["prompt_tokens_details"]?["cache_write_tokens"] ?? 0;
		Assert.Equal((int)upstream["prompt_tokens"]! - cached - written, (int)usage["input_tokens"]!);
		Assert.Equal((int)upstream["completion_tokens"]!, (int)usage["output_tokens"]!);
		Assert.Equal(cached, (int)usage["cache_read_input_tokens"]!);
		Assert.Equal(written, (int)usage["cache_creation_input_tokens"]!);
		Assert.Null(usage["cost"]);
	}

	[Theory]
	[MemberData(nameof(Streams))]
	public void Stream_MessageStart_CarriesIdModelAndEstimate(string name)
	{
		var sse = TranslationFixtures.OpenAi(name + ".stream.response.sse");
		var first = Validated(Run(sse))[0].Data["message"]!;

		var upstreamId = (string)JsonNode.Parse(sse.Split("data: ")[1].Split('\n')[0])!["id"]!;
		Assert.Equal("msg_" + upstreamId["gen-".Length..], (string)first["id"]!);
		Assert.Equal("deepseek/deepseek-v4.1-flash-1017", (string)first["model"]!);
		Assert.Equal(42, (int)first["usage"]!["input_tokens"]!);
		Assert.Null(first["stop_reason"]);
	}

	[Theory]
	[MemberData(nameof(Streams))]
	public void Stream_IsIdentical_WhateverTheChunking(string name)
	{
		var sse = TranslationFixtures.OpenAi(name + ".stream.response.sse");
		var whole = Run(sse);

		foreach (var size in new[] { 1, 2, 7, 64, 1000 })
			Assert.Equal(whole, Run(sse, chunkSize: size));
		foreach (var size in new[] { 1, 5, 13 })
			Assert.Equal(whole, RunBytes(sse, size));
	}

	[Theory]
	[MemberData(nameof(Streams))]
	public void Stream_WithoutDoneMarker_StillCompletes(string name)
	{
		var sse = TranslationFixtures.OpenAi(name + ".stream.response.sse").Replace("data: [DONE]", "");
		var events = Validated(Run(sse));
		Assert.Equal("message_stop", events[^1].Type);
	}

	[Theory]
	[MemberData(nameof(Streams))]
	public void Stream_DoesNotDoubleThinkingText_WhenReasoningArrivesTwice(string name)
	{
		var sse = TranslationFixtures.OpenAi(name + ".stream.response.sse");
		var source = ReadSource(sse);

		Assert.Equal(source.Reasoning, Joined(Validated(Run(sse)), "thinking_delta", "thinking"));
	}

	[Fact]
	public void Recordings_ContainTheTwoTerminalChunks_AndTheCommentLines()
	{
		var tool = ReadSource(TranslationFixtures.OpenAi("C2-one-tool-call.stream.response.sse"));
		Assert.Equal(2, tool.FinishChunks);
		Assert.True(ReadSource(TranslationFixtures.OpenAi("C5a-reasoning-object-high.stream.response.sse")).Comments > 0);
	}

	[Fact]
	public void Stream_C2_ProducesTheDocumentedEventSequence()
	{
		var events = Validated(Run(TranslationFixtures.OpenAi("C2-one-tool-call.stream.response.sse")));

		Assert.Equal(
			["message_start", "content_block_start", "content_block_delta", "content_block_stop", "message_delta", "message_stop"],
			Types(events));
		Assert.Equal("tool_use", (string)events[1].Block["type"]!);
		Assert.Equal("call_c86c0e4f4ded48fd885c677f", (string)events[1].Block["id"]!);
		Assert.Empty(events[1].Block["input"]!.AsObject());
		Assert.Equal("tool_use", (string)events[4].Delta["stop_reason"]!);
	}

	[Fact]
	public void Stream_C3_ParallelCalls_AreTwoSequentialBlocks_ThatStreamTheirArguments()
	{
		var events = Validated(Run(TranslationFixtures.OpenAi("C3-parallel-tool-calls.stream.response.sse")));

		var starts = events.Where(e => e.Type == "content_block_start").Select(e => (string)e.Block["type"]!).ToList();
		Assert.Equal(["text", "tool_use", "tool_use"], starts);
		Assert.True(events.Count(e => e.Type == "content_block_delta" && e.DeltaType == "input_json_delta") >= 2);
	}

	[Fact]
	public void Stream_C7_FinishLength_IsThinkingOnlyWithMaxTokens()
	{
		var events = Validated(Run(TranslationFixtures.OpenAi("C7-finish-length.stream.response.sse")));

		Assert.Equal(["thinking"], events.Where(e => e.Type == "content_block_start").Select(e => (string)e.Block["type"]!));
		Assert.Equal("max_tokens", (string)events.Single(e => e.Type == "message_delta").Delta["stop_reason"]!);
	}

	[Fact]
	public void Stream_WithoutEcho_NeverSendsASignature_AndStartsThinkingWithAnEmptyOne()
	{
		var events = Validated(Run(TranslationFixtures.OpenAi("C5a-reasoning-object-high.stream.response.sse")));

		Assert.DoesNotContain(events, e => e.Type == "content_block_delta" && e.DeltaType == "signature_delta");
		Assert.Equal(string.Empty, (string)events.First(e => e.Type == "content_block_start").Block["signature"]!);
	}

	[Fact]
	public void Stream_WithEcho_SendsATg1Signature_ThatDecodesToTheMergedReasoningDetails()
	{
		var sse = TranslationFixtures.OpenAi("C5a-reasoning-object-high.stream.response.sse");
		var source = ReadSource(sse);

		var events = Validated(Run(sse, Options(echo: true)));

		var signature = (string)events.Single(e => e.Type == "content_block_delta" && e.DeltaType == "signature_delta").Delta["signature"]!;
		Assert.StartsWith("tg1:", signature);
		var details = new ReasoningSignatureCodec().Decode(signature)!;
		Assert.Single(details);
		Assert.Equal(source.Reasoning, (string)details[0]!["text"]!);
		var stopIndex = events.FindIndex(e => e.Type == "content_block_stop");
		Assert.Equal("signature_delta", events[stopIndex - 1].DeltaType);
	}

	[Fact]
	public void Stream_WithPings_TurnsCommentLinesIntoPingEvents_AfterMessageStart()
	{
		var sse = TranslationFixtures.OpenAi("C5a-reasoning-object-high.stream.response.sse");
		var comments = ReadSource(sse).Comments;

		var events = Validated(Run(sse, Options(pings: true)));
		var withoutPings = Validated(Run(sse));

		Assert.Equal(comments, events.Count(e => e.Type == "ping"));
		Assert.DoesNotContain(withoutPings, e => e.Type == "ping");
		Assert.Equal(withoutPings.Count + comments, events.Count);
	}
}
