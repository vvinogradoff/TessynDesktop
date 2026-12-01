using System.Net;
using System.Text.Json.Nodes;
using TessynDesktop.Tests.ApiModels.Translation;

namespace TessynDesktop.Tests.ApiModels.Gateway;

/// <summary>FR.34.16 through the gateway: Type OpenAI is translated, in both directions, against fake upstream B with the recorded fixtures.</summary>
public sealed class TranslatedGatewayTests : IDisposable
{
	private readonly GatewayTestEnv _env = new();

	public void Dispose() => _env.Dispose();

	private Task<HttpResponseMessage> PostAsync(bool stream) =>
		_env.PostAsync(_env.ModelBId, GatewayTestEnv.CliBody(_env.ModelBId, stream, extra: ",\"thinking\":{\"type\":\"adaptive\"},\"output_config\":{\"effort\":\"high\"},\"metadata\":{\"user_id\":\"dev\"}"), bearer: _env.GatewayTokenB);

	[Fact]
	public async Task TC_AM_26_The_upstream_sees_chat_completions_with_the_key_and_the_provider_model_name()
	{
		_env.UpstreamB.Script = ctx => ctx.JsonAsync(200, TranslationFixtures.OpenAi("C1-plain-text.nostream.response.json"));
		using var response = await PostAsync(stream: false);

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		var seen = Assert.Single(_env.UpstreamB.Requests);
		Assert.Equal("/v1/chat/completions", seen.PathAndQuery);
		Assert.Equal("Bearer " + GatewayTestEnv.TestKey, seen.Header("Authorization"));
		var sent = seen.BodyJson!;
		Assert.Equal("z-ai/glm-test", (string)sent["model"]!);
		Assert.NotNull(sent["messages"]);
		Assert.Equal("high", (string)sent["reasoning"]!["effort"]!);
		Assert.Null(sent["metadata"]);
		Assert.DoesNotContain("user_id", seen.BodyText);
	}

	[Fact]
	public async Task TC_AM_54_A_non_streamed_answer_is_translated_to_an_Anthropic_message()
	{
		_env.UpstreamB.Script = ctx => ctx.JsonAsync(200, TranslationFixtures.OpenAi("C2-one-tool-call.nostream.response.json"));
		using var response = await PostAsync(stream: false);

		var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
		Assert.Equal("message", (string)json["type"]!);
		Assert.Equal("tool_use", (string)json["stop_reason"]!);
		Assert.Contains(json["content"]!.AsArray(), b => (string)b!["type"]! == "tool_use");
		Assert.Null(json["usage"]!["cost"]);
	}

	[Fact]
	public async Task TC_AM_54_A_streamed_answer_is_translated_flushed_event_by_event_and_valid()
	{
		var recorded = TranslationFixtures.OpenAi("C2-one-tool-call.stream.response.sse");
		_env.UpstreamB.Script = ctx => ctx.StreamAsync(recorded.Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(e => e + "\n\n"));
		using var response = await PostAsync(stream: true);

		Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.MediaType);
		var events = new AnthropicSseValidator().ValidateText(await response.Content.ReadAsStringAsync());
		Assert.Equal("message_start", events[0].Type);
		Assert.Equal("message_stop", events[^1].Type);
		Assert.Contains(events, e => e.Type == "content_block_start" && (string)e.Block["type"]! == "tool_use");
	}

	[Theory]
	[InlineData(429, 429, "rate_limit_error")]
	[InlineData(503, 529, "overloaded_error")]
	[InlineData(402, 402, "billing_error")]
	public async Task TC_AM_57_Provider_errors_become_Anthropic_errors(int upstream, int expected, string errorType)
	{
		_env.UpstreamB.Script = ctx => ctx.JsonAsync(upstream, """{"error":{"message":"nope","code":1}}""");
		using var response = await PostAsync(stream: false);

		Assert.Equal(expected, (int)response.StatusCode);
		var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
		Assert.Equal(errorType, (string)json["error"]!["type"]!);
		Assert.StartsWith("req_", (string)json["request_id"]!);
	}

	[Fact]
	public async Task TC_AM_57_A_401_from_the_provider_is_the_stated_key_message()
	{
		_env.UpstreamB.Script = ctx => ctx.JsonAsync(401, """{"error":{"message":"bad key","code":401}}""");
		using var response = await PostAsync(stream: false);

		Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
		var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
		Assert.Equal("API model 'GLM OA': the provider rejected the key. Check it in Settings > API Models.", (string)json["error"]!["message"]!);
	}

	[Fact]
	public async Task TC_AM_46_A_dropped_provider_connection_is_a_502_api_error()
	{
		_env.UpstreamB.Script = ctx => { ctx.Abort(); return Task.CompletedTask; };
		using var response = await PostAsync(stream: false);

		Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
		Assert.Equal("api_error", (string)JsonNode.Parse(await response.Content.ReadAsStringAsync())!["error"]!["type"]!);
	}

	[Fact]
	public async Task TC_AM_44_count_tokens_of_an_OpenAI_type_model_is_local_too()
	{
		using var response = await _env.PostAsync(_env.ModelBId, GatewayTestEnv.CliBody(_env.ModelBId), subPath: "/v1/messages/count_tokens", bearer: _env.GatewayTokenB);

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.True((int)JsonNode.Parse(await response.Content.ReadAsStringAsync())!["input_tokens"]! > 0);
		Assert.Empty(_env.UpstreamB.Requests);
	}

	[Fact]
	public async Task TC_AM_61_The_gateway_keeps_no_usage_state_and_sends_no_cost()
	{
		_env.UpstreamB.Script = ctx => ctx.JsonAsync(200, TranslationFixtures.OpenAi("C10a-usage-include.nostream.response.json"));
		for (var i = 0; i < 2; i++)
		{
			using var response = await PostAsync(stream: false);
			var text = await response.Content.ReadAsStringAsync();
			Assert.DoesNotContain("\"cost\"", text);
		}

		var members = typeof(TessynDesktop.Services.ApiModels.ApiModelGateway)
			.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
			.Select(f => f.FieldType.Name);
		Assert.DoesNotContain(members, n => n.Contains("Usage", StringComparison.Ordinal) || n.Contains("Cost", StringComparison.Ordinal));
	}
}
