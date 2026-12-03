using System.Text.Json.Nodes;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Gateway;

/// <summary>TC.AM.107 (FR.34.34): the 400 classifier and the shortener on their own.</summary>
public sealed class ContextGuardUnitTests
{
	[Theory]
	[InlineData("This model's maximum context length is 131072 tokens. However, you requested 150000 tokens.", 131_072)]
	[InlineData("prompt is too long: 210000 tokens > 200000 maximum", null)]
	[InlineData("Input is too long for requested model.", null)]
	[InlineData("The request exceeds the model's context window", null)]
	[InlineData("Requested 300,000 tokens; the context_length limit is 163,840", 163_840)]
	[InlineData("too many tokens in the request", null)]
	public void TC_AM_107_Context_messages_classify_as_Context(string message, int? limit)
	{
		var rejection = ApiProviderRejectionClassifier.Classify(message);

		Assert.Equal(ApiProviderRejectionKind.Context, rejection.Kind);
		Assert.Equal(limit, rejection.StatedLimitTokens);
	}

	[Theory]
	[InlineData("Invalid tool_call_id 'call_9' in messages[3]")]
	[InlineData("messages.2.content.0: unknown field 'cache_control'")]
	[InlineData("Unsupported parameter: 'reasoning'")]
	[InlineData("Invalid JSON in request body")]
	[InlineData("tool_use ids must be unique")]
	[InlineData("Invalid role 'developer'")]
	public void TC_AM_107_Request_part_messages_classify_as_Malformed(string message) =>
		Assert.Equal(ApiProviderRejectionKind.Malformed, ApiProviderRejectionClassifier.Classify(message).Kind);

	[Theory]
	[InlineData("Invalid request parameters")]
	[InlineData("Bad Request")]
	[InlineData("")]
	[InlineData(null)]
	public void TC_AM_107_Anything_else_is_Unclear(string? message) =>
		Assert.Equal(ApiProviderRejectionKind.Unclear, ApiProviderRejectionClassifier.Classify(message).Kind);

	[Fact]
	public void TC_AM_107_The_shortener_never_splits_a_tool_pair_and_keeps_the_current_exchange()
	{
		var body = GuardBodies.History("m", exchanges: 6, bigChars: 40_000);
		var original = body.ToJsonString();

		var result = ApiConversationShrinker.Shrink(body, targetTokens: 50_000);

		Assert.NotNull(result);
		Assert.Equal(original, body.ToJsonString()); // the input is not changed
		var messages = result.Body["messages"]!.AsArray();
		GuardBodies.AssertAnthropicPairing(messages);
		Assert.Contains("current question", result.Body.ToJsonString());
		Assert.Contains("toolu_cur", result.Body.ToJsonString());
		Assert.True(result.EstimatedTokens <= 50_000, $"estimate {result.EstimatedTokens}");
		Assert.Equal(GuardBodies.MessageCount(body) - messages.Count - 1, result.DroppedMessages); // the small first message is merged into the first kept one
		Assert.Equal(body["system"]!.ToJsonString(), result.Body["system"]!.ToJsonString());
	}

	[Fact]
	public void TC_AM_107_A_small_first_message_is_kept_and_a_large_one_is_dropped()
	{
		var small = ApiConversationShrinker.Shrink(GuardBodies.History("m", 6, 40_000), 50_000)!;
		Assert.Contains("session context", small.Body["messages"]![0]!.ToJsonString());

		var large = GuardBodies.History("m", 6, 40_000);
		large["messages"]![0]!["content"] = new string('c', 40_000); // 10,000 tokens: over 10 % of the target
		var result = ApiConversationShrinker.Shrink(large, 50_000)!;
		Assert.DoesNotContain("ccccccccccccccccccccc", result.Body.ToJsonString());
	}

	[Fact]
	public void TC_AM_107_When_no_cut_reaches_the_target_everything_before_the_current_exchange_goes()
	{
		var body = GuardBodies.History("m", 4, 40_000);

		var result = ApiConversationShrinker.Shrink(body, targetTokens: 10)!;

		var messages = result.Body["messages"]!.AsArray();
		Assert.Equal(3, messages.Count); // the current question (with the note) + its tool round; the first message is over 10 % of this tiny target
		Assert.Contains("current question", messages[0]!.ToJsonString());
		GuardBodies.AssertAnthropicPairing(messages);
	}

	[Fact]
	public void TC_AM_107_Nothing_to_leave_out_gives_no_result()
	{
		Assert.Null(ApiConversationShrinker.Shrink(GuardBodies.History("m", 0, 0), 10));
		Assert.Null(ApiConversationShrinker.Shrink(JsonNode.Parse("""{"messages":[{"role":"user","content":"hi"}]}""")!.AsObject(), 10));
	}

	[Fact]
	public void TC_AM_107_A_user_message_with_a_tool_result_is_never_a_cut()
	{
		Assert.False(ApiConversationShrinker.IsFreshUser(JsonNode.Parse(
			"""{"role":"user","content":[{"type":"tool_result","tool_use_id":"t","content":"x"},{"type":"text","text":"and more"}]}""")));
		Assert.True(ApiConversationShrinker.IsFreshUser(JsonNode.Parse("""{"role":"user","content":"hi"}""")));
		Assert.False(ApiConversationShrinker.IsFreshUser(JsonNode.Parse("""{"role":"assistant","content":"hi"}""")));
	}

	[Fact]
	public void TC_AM_107_An_image_counts_a_fixed_cost_not_its_base64()
	{
		var image = new JsonObject
		{
			["type"] = "image",
			["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/png", ["data"] = new string('A', 1_000_000) },
		};

		Assert.Equal(Constants.ApiModels.GuardBinaryBlockTokens, ApiRequestSizeEstimator.Tokens(image));
	}
}
