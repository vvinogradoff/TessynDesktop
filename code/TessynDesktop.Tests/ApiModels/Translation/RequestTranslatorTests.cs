using System.Text.Json.Nodes;
using TessynDesktop.Services.ApiModels.Translation;

namespace TessynDesktop.Tests.ApiModels.Translation;

/// <summary>Anthropic request to OpenAI request (spec 1), checked against the recorded OpenAI requests.</summary>
[Trait("TC", "AM.52")]
[Trait("TC", "AM.53")]
[Trait("TC", "AM.58")]
[Trait("TC", "AM.59")]
[Trait("TC", "AM.60")]
public class RequestTranslatorTests
{
	private const string Model = "deepseek/deepseek-v4.1-flash-1017";

	private readonly AnthropicToOpenAiRequestTranslator _translator = new();

	private JsonObject Translate(string anthropic, ApiModelTranslationOptions? options = null) =>
		JsonNode.Parse(_translator.Translate(anthropic, options ?? new ApiModelTranslationOptions(Model)).Json)!.AsObject();

	private const string WeatherTool = """
		{"name":"get_weather","description":"Get the current weather for a city.",
		 "input_schema":{"type":"object","properties":{"city":{"type":"string","description":"City name"}},"required":["city"]}}
		""";

	private const string TimeTool = """
		{"name":"get_time","description":"Get the current local time for a city.",
		 "input_schema":{"type":"object","properties":{"city":{"type":"string"}},"required":["city"]}}
		""";

	/// <summary>The recorded OpenAI request, with the parts the gateway adds or normalises.</summary>
	private JsonNode Recorded(string file, bool stripToolCallIndex = false)
	{
		var node = TranslationFixtures.OpenAiJson(file);
		if (stripToolCallIndex)
			foreach (var message in node["messages"]!.AsArray())
				foreach (var call in message!["tool_calls"]?.AsArray() ?? [])
					call!.AsObject().Remove("index");
		return node;
	}

	private void AssertEqualsRecorded(string recordedFile, JsonObject actual, string? reasoningJson = "{\"enabled\":false}", bool stripToolCallIndex = false)
	{
		var expected = Recorded(recordedFile, stripToolCallIndex).AsObject();
		expected.Remove("reasoning");
		if (reasoningJson != null)
			expected["reasoning"] = JsonNode.Parse(reasoningJson);
		Assert.True(JsonNode.DeepEquals(expected, actual), $"expected {expected.ToJsonString()}\nactual   {actual.ToJsonString()}");
	}

	[Fact]
	public void SystemStringToolsAndAuto_MatchTheRecordedRequest_C2()
	{
		var actual = Translate($$$$"""
			{"model":"claude-x","max_tokens":3000,"stream":true,
			 "system":"You are a concise assistant. Use tools when they help.",
			 "messages":[{"role":"user","content":"What's the weather in Paris?"}],
			 "tools":[{{{{WeatherTool}}}}],"tool_choice":{"type":"auto"}}
			""");

		AssertEqualsRecorded("C2-one-tool-call.stream.request.json", actual);
	}

	[Fact]
	public void AssistantTextWithToolUse_ThenToolResult_MatchTheRecordedFollowUp_C4()
	{
		var actual = Translate($$$$"""
			{"model":"claude-x","max_tokens":3000,"stream":false,
			 "system":"You are a concise assistant. Use tools when they help.",
			 "messages":[
			  {"role":"user","content":"What's the weather in Paris?"},
			  {"role":"assistant","content":[{"type":"text","text":"I'll check that for you.\n\n"},
			    {"type":"tool_use","id":"chatcmpl-tool-b624b03818ff5a0e","name":"get_weather","input":{"city":"Paris"}}]},
			  {"role":"user","content":[{"type":"tool_result","tool_use_id":"chatcmpl-tool-b624b03818ff5a0e","content":"{\"temp_c\": 18, \"conditions\": \"cloudy\"}"}]}],
			 "tools":[{{{{WeatherTool}}}}]}
			""");

		var expected = Recorded("C4-followup-tool-result.nostream.request.json", stripToolCallIndex: true).AsObject();
		expected.Remove("reasoning");
		expected["reasoning"] = JsonNode.Parse("{\"enabled\":false}");
		// the recorded arguments string has a space after the colon; ours is compact JSON, equal as JSON
		var recordedArgs = (string)expected["messages"]![2]!["tool_calls"]![0]!["function"]!["arguments"]!;
		expected["messages"]![2]!["tool_calls"]![0]!["function"]!["arguments"] = JsonNode.Parse(recordedArgs)!.ToJsonString();
		Assert.True(JsonNode.DeepEquals(expected, actual), actual.ToJsonString());
	}

	[Fact]
	public void ToolResultWithIsError_GetsAnErrorPrefix_C4Error()
	{
		var actual = Translate($$$$"""
			{"model":"claude-x","max_tokens":3000,
			 "messages":[
			  {"role":"user","content":"What's the weather in Paris?"},
			  {"role":"assistant","content":[{"type":"tool_use","id":"t1","name":"get_weather","input":{"city":"Paris"}}]},
			  {"role":"user","content":[{"type":"tool_result","tool_use_id":"t1","is_error":true,"content":"weather service unavailable (HTTP 503)"}]}],
			 "tools":[{{{{WeatherTool}}}}]}
			""");

		var recorded = Recorded("C4-followup-tool-error.nostream.request.json");
		var recordedTool = recorded["messages"]!.AsArray().Last()!;
		Assert.Equal("Error: weather service unavailable (HTTP 503)", (string)recordedTool["content"]!);
		var tool = actual["messages"]!.AsArray().Last()!;
		Assert.Equal("tool", (string)tool["role"]!);
		Assert.Equal((string)recordedTool["content"]!, (string)tool["content"]!);
		Assert.Equal("t1", (string)tool["tool_call_id"]!);
	}

	[Fact]
	public void ErrorPrefix_IsNotDoubled_AndEmptyResultsGetAPlaceholder()
	{
		var actual = Translate("""
			{"max_tokens":10,"messages":[
			 {"role":"assistant","content":[{"type":"tool_use","id":"a","name":"x","input":{}},{"type":"tool_use","id":"b","name":"y","input":{}}]},
			 {"role":"user","content":[
			  {"type":"tool_result","tool_use_id":"a","is_error":true,"content":"Error: already"},
			  {"type":"tool_result","tool_use_id":"b","content":[]}]}]}
			""");

		var messages = actual["messages"]!.AsArray();
		Assert.Equal("Error: already", (string)messages[1]!["content"]!);
		Assert.Equal("(no output)", (string)messages[2]!["content"]!);
	}

	[Theory]
	[InlineData("{\"type\":\"any\"}", "C8b-tool-choice-required", "\"required\"")]
	[InlineData("{\"type\":\"none\"}", "C8c-tool-choice-none", "\"none\"")]
	[InlineData("{\"type\":\"tool\",\"name\":\"get_weather\"}", "C8-tool-choice-forced", "{\"type\":\"function\",\"function\":{\"name\":\"get_weather\"}}")]
	public void ToolChoice_MatchesTheRecordedRequests_C8(string choice, string recorded, string expectedChoice)
	{
		var actual = Translate($$$$"""
			{"model":"claude-x","max_tokens":3000,"stream":false,
			 "system":"You are a concise assistant. Use tools when they help.",
			 "messages":[{"role":"user","content":"Hi there, how are you?"}],
			 "tools":[{{{{WeatherTool}}}},{{{{TimeTool}}}}],"tool_choice":{{{{choice}}}}}
			""");

		Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expectedChoice), actual["tool_choice"]));
		var expected = Recorded(recorded + ".nostream.request.json");
		Assert.True(JsonNode.DeepEquals(expected["tool_choice"], actual["tool_choice"]));
		Assert.True(JsonNode.DeepEquals(expected["tools"], actual["tools"]));
	}

	[Fact]
	public void DisableParallelToolUse_AddsParallelToolCallsFalse()
	{
		var actual = Translate($$$$"""
			{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"tools":[{{{{WeatherTool}}}}],
			 "tool_choice":{"type":"auto","disable_parallel_tool_use":true}}
			""");

		Assert.Equal("auto", (string)actual["tool_choice"]!);
		Assert.False((bool)actual["parallel_tool_calls"]!);
	}

	[Fact]
	public void Base64Image_BecomesADataUrl_C6b()
	{
		var recorded = Recorded("C6b-image-input-128px-blue.nostream.request.json");
		var userContent = recorded["messages"]!.AsArray().Last()!["content"]!.AsArray();
		var url = (string)userContent.First(p => (string?)p!["type"] == "image_url")!["image_url"]!["url"]!;
		var data = url[(url.IndexOf("base64,", StringComparison.Ordinal) + 7)..];
		var prompt = (string)userContent.First(p => (string?)p!["type"] == "text")!["text"]!;

		var actual = Translate($$$$"""
			{"max_tokens":9,"messages":[{"role":"user","content":[
			  {"type":"image","source":{"type":"base64","media_type":"image/png","data":"{{{{data}}}}"},"cache_control":{"type":"ephemeral"}},
			  {"type":"text","text":{{{{JsonValue.Create(prompt)!.ToJsonString()}}}}}]}]}
			""");

		var parts = actual["messages"]![0]!["content"]!.AsArray();
		Assert.Equal(url, (string)parts[0]!["image_url"]!["url"]!);
		Assert.Equal(prompt, (string)parts[1]!["text"]!);
		Assert.DoesNotContain("cache_control", actual.ToJsonString());
	}

	[Fact]
	public void UrlImage_AndPdfDocument_AndTextDocument()
	{
		var actual = Translate("""
			{"max_tokens":9,"messages":[{"role":"user","content":[
			  {"type":"image","source":{"type":"url","url":"https://example.com/a.png"}},
			  {"type":"document","title":"spec.pdf","source":{"type":"base64","media_type":"application/pdf","data":"QUJD"}},
			  {"type":"document","source":{"type":"text","media_type":"text/plain","data":"plain body"}},
			  {"type":"text","text":"summarise"}]}]}
			""");

		var parts = actual["messages"]![0]!["content"]!.AsArray();
		Assert.Equal("https://example.com/a.png", (string)parts[0]!["image_url"]!["url"]!);
		Assert.Equal("file", (string)parts[1]!["type"]!);
		Assert.Equal("spec.pdf", (string)parts[1]!["file"]!["filename"]!);
		Assert.Equal("data:application/pdf;base64,QUJD", (string)parts[1]!["file"]!["file_data"]!);
		Assert.Equal("plain body", (string)parts[2]!["text"]!);
		Assert.Equal("summarise", (string)parts[3]!["text"]!);
	}

	[Fact]
	public void ImageInsideAToolResult_MovesToTheFollowingUserMessage()
	{
		var actual = Translate("""
			{"max_tokens":9,"messages":[
			 {"role":"assistant","content":[{"type":"tool_use","id":"r1","name":"Read","input":{"file_path":"a.png"}}]},
			 {"role":"user","content":[
			  {"type":"tool_result","tool_use_id":"r1","content":[
			    {"type":"text","text":"line one"},
			    {"type":"image","source":{"type":"base64","media_type":"image/png","data":"AAAA"}},
			    {"type":"text","text":"line two"}]},
			  {"type":"text","text":"what is it?"}]}]}
			""");

		var messages = actual["messages"]!.AsArray();
		Assert.Equal(3, messages.Count);
		Assert.Equal("tool", (string)messages[1]!["role"]!);
		Assert.Equal("line one\nline two", (string)messages[1]!["content"]!);
		var user = messages[2]!["content"]!.AsArray();
		Assert.Equal("[image returned by tool call r1]", (string)user[0]!["text"]!);
		Assert.Equal("data:image/png;base64,AAAA", (string)user[1]!["image_url"]!["url"]!);
		Assert.Equal("what is it?", (string)user[2]!["text"]!);
	}

	[Fact]
	public void ToolMessages_ComeFirst_EvenWhenTheUserTextPrecedesThem()
	{
		var actual = Translate("""
			{"max_tokens":9,"messages":[
			 {"role":"assistant","content":[{"type":"tool_use","id":"a","name":"x","input":{}},{"type":"tool_use","id":"b","name":"y","input":{}}]},
			 {"role":"user","content":[{"type":"text","text":"note"},
			   {"type":"tool_result","tool_use_id":"a","content":"A"},{"type":"tool_result","tool_use_id":"b","content":"B"}]}]}
			""");

		Assert.Equal(["assistant", "tool", "tool", "user"], actual["messages"]!.AsArray().Select(m => (string)m!["role"]!));
		Assert.Equal("note", (string)actual["messages"]![3]!["content"]!);
	}

	[Fact]
	public void AssistantToolUse_BecomesToolCalls_WithCompactJsonArguments_AndNullContent()
	{
		var actual = Translate("""
			{"max_tokens":9,"messages":[{"role":"assistant","content":[
			  {"type":"tool_use","id":"t1","name":"f","input":{"a":1,"s":"héllo"}},
			  {"type":"tool_use","id":"t2","name":"g","input":{}}]}]}
			""");

		var message = actual["messages"]![0]!;
		Assert.Null(message["content"]);
		var calls = message["tool_calls"]!.AsArray();
		Assert.Equal("{\"a\":1,\"s\":\"héllo\"}", (string)calls[0]!["function"]!["arguments"]!);
		Assert.Equal("{}", (string)calls[1]!["function"]!["arguments"]!);
		Assert.Equal("function", (string)calls[0]!["type"]!);
	}

	[Fact]
	public void AssistantTextBlocks_AreConcatenated_AndThinkingOnlyTurnsAreDropped()
	{
		var actual = Translate("""
			{"max_tokens":9,"messages":[
			 {"role":"user","content":"hi"},
			 {"role":"assistant","content":[{"type":"thinking","thinking":"hm","signature":""},{"type":"text","text":"a"},{"type":"text","text":"b"}]},
			 {"role":"assistant","content":[{"type":"redacted_thinking","data":"zz"}]}]}
			""");

		var messages = actual["messages"]!.AsArray();
		Assert.Equal(2, messages.Count);
		Assert.Equal("ab", (string)messages[1]!["content"]!);
		Assert.DoesNotContain("hm", actual.ToJsonString());
	}

	[Fact]
	public void AdjacentUserMessages_AreMerged()
	{
		var actual = Translate("""{"max_tokens":9,"messages":[{"role":"user","content":"one"},{"role":"user","content":[{"type":"text","text":"two"}]}]}""");

		var messages = actual["messages"]!.AsArray();
		Assert.Single(messages);
		Assert.Equal(["one", "two"], messages[0]!["content"]!.AsArray().Select(p => (string)p!["text"]!));
	}

	[Fact]
	public void SystemBlocks_AreJoined_AndTheBillingHeaderBlockIsDropped()
	{
		var actual = Translate("""
			{"max_tokens":9,"system":[
			  {"type":"text","text":"x-anthropic-billing-header: cc_version=1; cc_entrypoint=sdk-cli;"},
			  {"type":"text","text":"first","cache_control":{"type":"ephemeral"}},
			  {"type":"text","text":"second"}],
			 "messages":[{"role":"user","content":"hi"}]}
			""");

		Assert.Equal("first\n\nsecond", (string)actual["messages"]![0]!["content"]!);
		Assert.Equal("system", (string)actual["messages"]![0]!["role"]!);
	}

	[Fact]
	public void SystemRoleMessageInTheArray_StaysASystemMessage()
	{
		var actual = Translate("""{"max_tokens":9,"messages":[{"role":"user","content":"a"},{"role":"system","content":"# Environment"}]}""");

		Assert.Equal(["user", "system"], actual["messages"]!.AsArray().Select(m => (string)m!["role"]!));
	}

	[Fact]
	public void ModelIsReplaced_AndMetadataUserIdNeverReachesTheProvider()
	{
		var request = _translator.Translate("""
			{"model":"claude-opus","max_tokens":9,"stream":true,"messages":[{"role":"user","content":"hi"}],
			 "metadata":{"user_id":"{\"device_id\":\"abc123secret\",\"session_id\":\"s\"}"}}
			""", new ApiModelTranslationOptions("provider/m"));

		var json = JsonNode.Parse(request.Json)!;
		Assert.Equal("provider/m", (string)json["model"]!);
		Assert.True(request.Stream);
		Assert.DoesNotContain("abc123secret", request.Json);
		Assert.DoesNotContain("metadata", request.Json);
		Assert.DoesNotContain("user_id", request.Json);
		Assert.Null(json["user"]);
	}

	[Fact]
	public void SamplingFields_AreCopied_AndStopSequencesTruncatedToFour()
	{
		var actual = Translate("""
			{"max_tokens":99,"temperature":0.2,"top_p":0.9,"top_k":40,"stop_sequences":["a","b","c","d","e"],
			 "messages":[{"role":"user","content":"hi"}]}
			""");

		Assert.Equal(99, (int)actual["max_tokens"]!);
		Assert.Equal(0.2, (double)actual["temperature"]!);
		Assert.Equal(0.9, (double)actual["top_p"]!);
		Assert.Equal(40, (int)actual["top_k"]!);
		Assert.Equal(["a", "b", "c", "d"], actual["stop"]!.AsArray().Select(s => (string)s!));
	}

	[Fact]
	public void DroppedFields_DoNotAppear()
	{
		var actual = Translate("""
			{"max_tokens":9,"messages":[{"role":"user","content":"hi"}],
			 "context_management":{"edits":[]},"container":"c","service_tier":"auto","speed":"fast","mcp_servers":[{"name":"m"}],
			 "anthropic_beta":["x"]}
			""");

		foreach (var key in new[] { "context_management", "container", "service_tier", "speed", "mcp_servers", "anthropic_beta" })
			Assert.Null(actual[key]);
	}

	[Fact]
	public void StructuredOutput_BecomesResponseFormat()
	{
		var actual = Translate("""
			{"max_tokens":9,"messages":[{"role":"user","content":"hi"}],
			 "output_config":{"effort":"low","format":{"type":"json_schema","schema":{"type":"object","properties":{"a":{"type":"string"}}}}}}
			""");

		var format = actual["response_format"]!;
		Assert.Equal("json_schema", (string)format["type"]!);
		Assert.Equal("response", (string)format["json_schema"]!["name"]!);
		Assert.True((bool)format["json_schema"]!["strict"]!);
		Assert.Equal("object", (string)format["json_schema"]!["schema"]!["type"]!);
	}

	// ---- tools ----

	[Fact]
	public void ToolDefinitions_AreStrippedToNameDescriptionParameters_AndSchemaDraftRemoved()
	{
		var actual = Translate("""
			{"max_tokens":9,"messages":[{"role":"user","content":"hi"}],"tools":[
			 {"name":"t","description":"d","type":"custom","strict":true,"defer_loading":true,"eager_input_streaming":true,
			  "input_examples":[{"a":1}],"cache_control":{"type":"ephemeral"},
			  "input_schema":{"$schema":"https://json-schema.org/draft/2020-12/schema","type":"object","properties":{"a":{"type":"string"}},"additionalProperties":false}}]}
			""");

		var tool = actual["tools"]![0]!;
		Assert.Equal("function", (string)tool["type"]!);
		Assert.Equal(["name", "description", "parameters"], tool["function"]!.AsObject().Select(p => p.Key));
		Assert.Null(tool["function"]!["parameters"]!["$schema"]);
		Assert.False((bool)tool["function"]!["parameters"]!["additionalProperties"]!);
		Assert.DoesNotContain("cache_control", actual.ToJsonString());
		Assert.DoesNotContain("defer_loading", actual.ToJsonString());
	}

	[Fact]
	public void ServerTools_AreDropped_AndAnEmptyToolListOmitsToolChoice()
	{
		var request = _translator.Translate("""
			{"max_tokens":9,"messages":[{"role":"user","content":"hi"}],
			 "tools":[{"type":"web_search_20250305","name":"web_search"},{"type":"bash_20250124","name":"bash"}],
			 "tool_choice":{"type":"auto"}}
			""", new ApiModelTranslationOptions(Model));

		var json = JsonNode.Parse(request.Json)!;
		Assert.Null(json["tools"]);
		Assert.Null(json["tool_choice"]);
		Assert.Equal(2, request.Warnings.Count(w => w.Contains("server tool")));
	}

	[Fact]
	public void ServerTools_AreDroppedNextToCustomTools()
	{
		var actual = Translate($$$$"""
			{"max_tokens":9,"messages":[{"role":"user","content":"hi"}],
			 "tools":[{"type":"web_search_20250305","name":"web_search"},{{{{WeatherTool}}}}]}
			""");

		Assert.Equal(["get_weather"], actual["tools"]!.AsArray().Select(t => (string)t!["function"]!["name"]!));
	}

	// ---- reasoning ----

	[Theory]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}]}""", """{"enabled":false}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"thinking":{"type":"disabled"}}""", """{"enabled":false}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"thinking":{"type":"disabled"},"output_config":{"effort":"high"}}""", """{"enabled":false}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"thinking":{"type":"adaptive"}}""", """{"enabled":true}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"thinking":{"type":"adaptive","display":"updates"},"output_config":{"effort":"high"}}""", """{"effort":"high"}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"output_config":{"effort":"xhigh"}}""", """{"effort":"xhigh"}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"output_config":{"effort":"medium"},"thinking":{"type":"adaptive"}}""", """{"effort":"medium"}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"output_config":{"effort":"max"},"thinking":{"type":"adaptive"}}""", """{"effort":"max"}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"output_config":{"effort":"bogus"},"thinking":{"type":"adaptive"}}""", """{"enabled":true}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"thinking":{"type":"enabled"}}""", """{"enabled":true}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"thinking":{"type":"enabled","budget_tokens":1000}}""", """{"effort":"low"}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"thinking":{"type":"enabled","budget_tokens":5000}}""", """{"effort":"medium"}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"thinking":{"type":"enabled","budget_tokens":20000}}""", """{"effort":"high"}""")]
	[InlineData("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"thinking":{"type":"enabled","budget_tokens":30000}}""", """{"effort":"max"}""")]
	public void Reasoning_IsMapped(string request, string expected)
	{
		var actual = Translate(request);

		Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual["reasoning"]), actual["reasoning"]!.ToJsonString());
		Assert.Null(actual["reasoning_effort"]);
	}

	[Fact]
	public void ThinkingBudget_UsesMaxTokens_WhenTheModelSupportsIt_C5d()
	{
		var actual = Translate(
			"""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"thinking":{"type":"enabled","budget_tokens":1000}}""",
			new ApiModelTranslationOptions(Model, ReasoningSupportsMaxTokens: true));

		Assert.Equal(1000, (int)actual["reasoning"]!["max_tokens"]!);
		Assert.Equal(1000, (int)Recorded("C5d-reasoning-max_tokens.nostream.request.json")["reasoning"]!["max_tokens"]!);
	}

	[Fact]
	public void Reasoning_MatchesTheRecordedRequests_C5()
	{
		foreach (var (file, effort) in new[] { ("C5h-effort-medium", "medium"), ("C5i-effort-xhigh", "xhigh"), ("C5k-effort-max", "max") })
		{
			var actual = Translate($$$$"""{"max_tokens":9,"messages":[{"role":"user","content":"x"}],"output_config":{"effort":"{{{{effort}}}}"}}""");
			var recorded = Recorded(file + ".nostream.request.json");
			Assert.Equal((string)(recorded["reasoning"]?["effort"] ?? recorded["reasoning_effort"])!, (string)actual["reasoning"]!["effort"]!);
		}

		Assert.True(JsonNode.DeepEquals(Recorded("C5c-reasoning-disabled.nostream.request.json")["reasoning"], Translate("""{"max_tokens":9,"messages":[{"role":"user","content":"x"}]}""")["reasoning"]));
	}

	// ---- thinking in history ----

	private static string ThinkingHistory(string signature) => $$$$"""
		{"max_tokens":9,"messages":[
		 {"role":"user","content":"weather?"},
		 {"role":"assistant","content":[{"type":"thinking","thinking":"I should call the tool","signature":"{{{{signature}}}}"},
		   {"type":"tool_use","id":"t1","name":"get_weather","input":{"city":"Paris"}}]},
		 {"role":"user","content":[{"type":"tool_result","tool_use_id":"t1","content":"18C"}]}]}
		""";

	[Fact]
	public void ThinkingBlocksInHistory_AreDroppedByDefault_C5e()
	{
		var actual = Translate(ThinkingHistory(""));

		var assistant = actual["messages"]![1]!;
		Assert.Null(assistant["reasoning"]);
		Assert.Null(assistant["reasoning_details"]);
		Assert.DoesNotContain("I should call the tool", actual.ToJsonString());
	}

	[Fact]
	public void ThinkingBlocksInHistory_AreEchoedAsReasoningDetails_WhenEchoReasoningIsOn_C5g()
	{
		var details = new JsonArray(new JsonObject { ["type"] = "reasoning.text", ["text"] = "I should call the tool", ["format"] = "unknown", ["index"] = 0 });
		var signature = new ReasoningSignatureCodec().Encode(details);

		var actual = Translate(ThinkingHistory(signature), new ApiModelTranslationOptions(Model, EchoReasoning: true));

		var assistant = actual["messages"]![1]!;
		Assert.True(JsonNode.DeepEquals(details, assistant["reasoning_details"]));
		Assert.Null(assistant["reasoning"]);
		var recorded = Recorded("C5g-loop-reasoning_details-sent.nostream.request.json")["messages"]!.AsArray().First(m => m!["tool_calls"] != null)!;
		Assert.NotNull(recorded["reasoning_details"]);
	}

	[Fact]
	public void ThinkingBlockWithAnEmptySignature_IsEchoedAsPlainReasoning_C5f()
	{
		var actual = Translate(ThinkingHistory(""), new ApiModelTranslationOptions(Model, EchoReasoning: true));

		Assert.Equal("I should call the tool", (string)actual["messages"]![1]!["reasoning"]!);
		Assert.Null(actual["messages"]![1]!["reasoning_details"]);
	}

	[Fact]
	public void Echo_OnlyAppliesToAssistantTurnsWithToolCalls()
	{
		var actual = Translate("""
			{"max_tokens":9,"messages":[{"role":"user","content":"x"},
			 {"role":"assistant","content":[{"type":"thinking","thinking":"hmm","signature":""},{"type":"text","text":"answer"}]}]}
			""", new ApiModelTranslationOptions(Model, EchoReasoning: true));

		Assert.Null(actual["messages"]![1]!["reasoning"]);
	}

	[Fact]
	public void UnicodeIsNotEscaped()
	{
		var request = _translator.Translate("""{"max_tokens":9,"messages":[{"role":"user","content":"héllo 世界"}]}""", new ApiModelTranslationOptions(Model));

		Assert.Contains("héllo 世界", request.Json);
	}

	[Fact]
	public void ToolReferenceInAToolResult_BecomesText()
	{
		var actual = Translate("""
			{"max_tokens":9,"messages":[
			 {"role":"assistant","content":[{"type":"tool_use","id":"a","name":"ToolSearch","input":{}}]},
			 {"role":"user","content":[{"type":"tool_result","tool_use_id":"a","content":[{"type":"tool_reference","tool_name":"mcp__x__y"}]}]}]}
			""");

		Assert.Equal("[tool reference: mcp__x__y]", (string)actual["messages"]![1]!["content"]!);
	}

	[Theory]
	[InlineData("not json")]
	[InlineData("[1,2]")]
	public void InvalidInput_ThrowsArgumentException(string input)
	{
		Assert.Throws<ArgumentException>(() => _translator.Translate(input, new ApiModelTranslationOptions(Model)));
	}

	[Fact]
	public void Translation_IsDeterministic_AndKeepsNoStateBetweenCalls()
	{
		const string request = """{"max_tokens":9,"messages":[{"role":"user","content":"x"}]}""";

		Assert.Equal(_translator.Translate(request, new ApiModelTranslationOptions(Model)).Json, new AnthropicToOpenAiRequestTranslator().Translate(request, new ApiModelTranslationOptions(Model)).Json);
	}
}
