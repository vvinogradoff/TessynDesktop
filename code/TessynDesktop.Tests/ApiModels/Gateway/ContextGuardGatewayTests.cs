using System.Net;
using System.Text.Json.Nodes;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Tests.ApiModels.Translation;

namespace TessynDesktop.Tests.ApiModels.Gateway;

/// <summary>
/// FR.34.34 (one shortened retry after a provider 400) and FR.34.35 (the tool-load warning) through the gateway, against fake upstream A
/// (Type Anthropic, window 1,000,000) and fake upstream B (Type OpenAI, no window: the 128,000 fallback). TC.AM.103–TC.AM.106, TC.AM.108.
/// </summary>
public sealed class ContextGuardGatewayTests : IDisposable
{
	private const string AnthropicOk =
		"""{"id":"msg_1","type":"message","role":"assistant","model":"m","content":[{"type":"text","text":"ok"}],"stop_reason":"end_turn","usage":{"input_tokens":1,"output_tokens":1}}""";

	private const string ContextError =
		"""{"error":{"message":"This model's maximum context length is 131072 tokens. However, you requested 150000 tokens.","code":400}}""";

	private const string VeniceError = """{"error":{"message":"Invalid request parameters"}}""";

	private readonly RecordingSessionNotices _notices = new();
	private readonly GatewayTestEnv _env;

	public ContextGuardGatewayTests()
	{
		_env = new GatewayTestEnv(notices: _notices);
	}

	public void Dispose() => _env.Dispose();

	private sealed record Target(FakeUpstream Upstream, string ModelId, string Token, bool Translated);

	private Target A => new(_env.UpstreamA, _env.ModelAId, _env.GatewayToken, false);

	private Target B => new(_env.UpstreamB, _env.ModelBId, _env.GatewayTokenB, true);

	private Target Of(bool translated) => translated ? B : A;

	private static string Ok(Target target) =>
		target.Translated ? TranslationFixtures.OpenAi("C1-plain-text.nostream.response.json") : AnthropicOk;

	/// <summary>Answers the n-th request (0-based) with the n-th (status, body); the last one repeats.</summary>
	private static void Script(Target target, params (int Status, string Body)[] answers)
	{
		var count = -1;
		target.Upstream.Script = ctx =>
		{
			var n = Math.Min(Interlocked.Increment(ref count), answers.Length - 1);
			return ctx.JsonAsync(answers[n].Status, answers[n].Body);
		};
	}

	private Task<HttpResponseMessage> PostAsync(Target target, JsonObject body, string? token = null) =>
		_env.PostAsync(target.ModelId, body.ToJsonString(), bearer: token ?? target.Token);

	private static JsonObject LargeHistory(Target target, JsonArray? tools = null) =>
		GuardBodies.History(target.ModelId, exchanges: 6, bigChars: 40_000, tools: tools);

	private static void AssertPairing(Target target, JsonNode sent)
	{
		var messages = sent["messages"]!.AsArray();
		if (target.Translated)
			GuardBodies.AssertOpenAiPairing(messages);
		else
			GuardBodies.AssertAnthropicPairing(messages);
	}

	// ---- TC.AM.103 ----

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TC_AM_103_A_context_400_is_retried_once_shortened_with_the_tool_pairs_intact(bool translated)
	{
		var target = Of(translated);
		Script(target, (400, ContextError), (200, Ok(target)));
		var body = LargeHistory(target);

		using var response = await PostAsync(target, body);

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		var seen = target.Upstream.Requests;
		Assert.Equal(2, seen.Count);
		var first = seen[0].BodyJson!;
		var retry = seen[1].BodyJson!;
		Assert.True(GuardBodies.MessageCount(retry) < GuardBodies.MessageCount(first));
		Assert.True(seen[1].Body.Length < seen[0].Body.Length / 2 + 1000, "the retry is about half the size or less");
		Assert.Contains("earlier messages were left out of this request", seen[1].BodyText);
		Assert.Contains("session context", seen[1].BodyText);
		Assert.Contains("current question", seen[1].BodyText);
		AssertPairing(target, retry);

		var notice = Assert.Single(_notices.Posted);
		Assert.Equal(GatewayTestEnv.NodeId, notice.NodeId);
		Assert.Contains("Compact the session", notice.Text);
	}

	[Fact]
	public async Task TC_AM_103_The_first_message_of_the_retry_opens_with_the_note_and_holds_no_tool_result()
	{
		var target = A;
		Script(target, (400, VeniceError), (200, AnthropicOk));

		using var response = await PostAsync(target, LargeHistory(target));

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		var retry = target.Upstream.Requests[1].BodyJson!;
		var head = retry["messages"]![0]!;
		Assert.Equal("user", (string)head["role"]!);
		var blocks = head["content"]!.AsArray();
		Assert.DoesNotContain(blocks, b => (string)b!["type"]! == "tool_result");
		Assert.Contains(blocks, b => ((string?)b!["text"] ?? "").StartsWith("[Tessyn: ", StringComparison.Ordinal));
		Assert.Equal("deepseek/deepseek-v4.1-flash-1017", (string)retry["model"]!);
	}

	// ---- TC.AM.104 ----

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TC_AM_104_A_retry_refused_again_gives_the_CLI_the_original_error(bool translated)
	{
		var target = Of(translated);
		Script(target, (400, VeniceError), (400, """{"error":{"message":"second refusal"}}"""));

		using var response = await PostAsync(target, LargeHistory(target));

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		var text = await response.Content.ReadAsStringAsync();
		Assert.Contains("Invalid request parameters", text);
		Assert.DoesNotContain("second refusal", text);
		Assert.Equal(2, target.Upstream.Requests.Count);
		Assert.Empty(_notices.Posted);
	}

	[Fact]
	public async Task TC_AM_104_A_retry_answered_with_another_error_passes_that_error_on()
	{
		var target = B;
		Script(target, (400, ContextError), (429, """{"error":{"message":"slow down","code":429}}"""));

		using var response = await PostAsync(target, LargeHistory(target));

		Assert.Equal(429, (int)response.StatusCode);
		Assert.Equal(2, target.Upstream.Requests.Count);
	}

	// ---- TC.AM.105 ----

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TC_AM_105_A_malformed_400_is_not_retried(bool translated)
	{
		var target = Of(translated);
		Script(target, (400, """{"error":{"message":"Invalid tool_call_id 'call_9' in messages[3]"}}"""));

		using var response = await PostAsync(target, LargeHistory(target));

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		Assert.Single(target.Upstream.Requests);
		Assert.Empty(_notices.Posted);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TC_AM_105_An_unclear_400_on_a_small_request_is_not_retried(bool translated)
	{
		var target = Of(translated);
		Script(target, (400, VeniceError));

		using var response = await PostAsync(target, GuardBodies.History(target.ModelId, exchanges: 3, bigChars: 100));

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		Assert.Single(target.Upstream.Requests);
		Assert.Contains("Invalid request parameters", await response.Content.ReadAsStringAsync());
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TC_AM_105_A_context_400_with_no_earlier_exchange_is_not_retried(bool translated)
	{
		var target = Of(translated);
		Script(target, (400, ContextError));

		using var response = await PostAsync(target, GuardBodies.History(target.ModelId, exchanges: 0, bigChars: 0));

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		Assert.Single(target.Upstream.Requests);
	}

	[Fact]
	public async Task TC_AM_105_A_request_without_a_session_is_never_retried()
	{
		var target = B;
		Script(target, (400, ContextError), (200, Ok(target)));
		var model = _env.Registry.Find(target.ModelId)!;
		var body = System.Text.Encoding.UTF8.GetBytes(LargeHistory(target).ToJsonString());
		var writer = new BufferedGatewayWriter();

		var result = await _env.Gateway.ProcessAsync(
			new ApiGatewayCall(model, GatewayTestEnv.TestKey, ApiGatewayOperation.Messages, string.Empty, body, []), writer, CancellationToken.None);

		Assert.Equal(400, result.Status);
		Assert.Single(target.Upstream.Requests);
	}

	// ---- TC.AM.106 ----

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TC_AM_106_After_a_retry_the_next_request_of_the_turn_is_shortened_before_it_is_sent(bool translated)
	{
		var target = Of(translated);
		Script(target, (400, ContextError), (200, Ok(target)));
		var body = LargeHistory(target);
		using (var first = await PostAsync(target, body))
			Assert.Equal(HttpStatusCode.OK, first.StatusCode);

		var next = GuardBodies.NextToolRound(body, "toolu_next");
		using var second = await PostAsync(target, next);

		Assert.Equal(HttpStatusCode.OK, second.StatusCode);
		var seen = target.Upstream.Requests;
		Assert.Equal(3, seen.Count);
		Assert.True(seen[2].Body.Length < seen[0].Body.Length / 2 + 1000, "the next request of the turn went out shortened");
		Assert.Contains("toolu_next", seen[2].BodyText);
		AssertPairing(target, seen[2].BodyJson!);
		Assert.Single(_notices.Posted);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TC_AM_106_A_second_400_in_the_same_turn_is_not_retried(bool translated)
	{
		var target = Of(translated);
		Script(target, (400, ContextError), (200, Ok(target)), (400, ContextError));
		var body = LargeHistory(target);
		using (var first = await PostAsync(target, body))
			Assert.Equal(HttpStatusCode.OK, first.StatusCode);

		using var second = await PostAsync(target, GuardBodies.NextToolRound(body, "toolu_next"));

		Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
		Assert.Equal(3, target.Upstream.Requests.Count);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TC_AM_106_A_new_turn_is_sent_in_full(bool translated)
	{
		var target = Of(translated);
		Script(target, (400, ContextError), (200, Ok(target)));
		var body = LargeHistory(target);
		using (var first = await PostAsync(target, body))
			Assert.Equal(HttpStatusCode.OK, first.StatusCode);

		using var second = await PostAsync(target, GuardBodies.NextTurn(body, "a brand new question"));

		Assert.Equal(HttpStatusCode.OK, second.StatusCode);
		var seen = target.Upstream.Requests;
		Assert.Equal(3, seen.Count);
		Assert.True(seen[2].Body.Length > seen[0].Body.Length, "the new turn carries the whole history");
		Assert.DoesNotContain("earlier messages were left out", seen[2].BodyText);
	}

	// ---- TC.AM.108 ----

	[Fact]
	public async Task TC_AM_108_A_large_tool_set_on_the_fallback_window_warns_once_per_session_and_model()
	{
		var target = B;
		Script(target, (200, Ok(target)));
		var tools = GuardBodies.Tools(50, 2_200); // ~110,000 chars, ~27,500 tokens: over 20 % of 128,000

		using (var first = await PostAsync(target, GuardBodies.History(target.ModelId, 1, 100, tools: tools)))
			Assert.Equal(HttpStatusCode.OK, first.StatusCode);
		using (var again = await PostAsync(target, GuardBodies.History(target.ModelId, 2, 100, tools: tools)))
			Assert.Equal(HttpStatusCode.OK, again.StatusCode);

		var notice = Assert.Single(_notices.Posted);
		Assert.Equal(GatewayTestEnv.NodeId, notice.NodeId);
		Assert.Contains("GLM OA", notice.Text);
		Assert.Contains("128,000-token context window", notice.Text);
		Assert.Contains("Tools button", notice.Text);

		var otherToken = _env.Tokens.Mint("node-t", target.ModelId);
		using (var other = await PostAsync(target, GuardBodies.History(target.ModelId, 1, 100, tools: tools), otherToken))
			Assert.Equal(HttpStatusCode.OK, other.StatusCode);
		Assert.Equal(2, _notices.Posted.Count);
		Assert.Equal("node-t", _notices.Posted[1].NodeId);

		// The warning never changes the request.
		Assert.All(target.Upstream.Requests, r => Assert.Equal(50, r.BodyJson!["tools"]!.AsArray().Count));
	}

	[Fact]
	public async Task TC_AM_108_A_small_tool_set_or_a_large_window_does_not_warn()
	{
		Script(B, (200, Ok(B)));
		Script(A, (200, AnthropicOk));

		using (var small = await PostAsync(B, GuardBodies.History(B.ModelId, 1, 100, tools: GuardBodies.Tools(10, 500))))
			Assert.Equal(HttpStatusCode.OK, small.StatusCode);
		using (var wide = await PostAsync(A, GuardBodies.History(A.ModelId, 1, 100, tools: GuardBodies.Tools(50, 2_200))))
			Assert.Equal(HttpStatusCode.OK, wide.StatusCode);

		Assert.Empty(_notices.Posted);
		var sent = Assert.Single(A.Upstream.Requests).BodyJson!;
		Assert.Equal(50, sent["tools"]!.AsArray().Count);
	}
}
