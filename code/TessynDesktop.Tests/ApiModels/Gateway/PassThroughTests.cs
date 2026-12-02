using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using TessynDesktop.Tests.ApiModels.Translation;

namespace TessynDesktop.Tests.ApiModels.Gateway;

/// <summary>TC.AM.48-51 (FR.34.15): Type Anthropic is a pass-through with two body edits, a header allow/strip list and an unchanged answer.</summary>
public sealed class PassThroughTests : IDisposable
{
	private const string OkMessage = """{"id":"msg_1","type":"message","role":"assistant","content":[{"type":"text","text":"ok"}],"stop_reason":"end_turn","usage":{"input_tokens":1,"output_tokens":1}}""";

	private readonly GatewayTestEnv _env = new();

	public PassThroughTests()
	{
		_env.UpstreamA.Script = ctx => ctx.JsonAsync(200, OkMessage);
	}

	public void Dispose() => _env.Dispose();

	private async Task<FakeUpstreamRequest> ForwardAsync(string body, Action<HttpRequestMessage>? configure = null)
	{
		using var response = await _env.PostAsync(_env.ModelAId, body, configure: configure);
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		return Assert.Single(_env.UpstreamA.Requests);
	}

	// ---- TC.AM.48 ----

	[Fact]
	public async Task TC_AM_48_The_model_is_replaced_and_user_id_removed_everything_else_is_byte_equal()
	{
		var tools = string.Join(",", Enumerable.Range(1, 14).Select(i => """{"name":"tool_N","description":"d é N","input_schema":{"type":"object","properties":{"a":{"type":"string"}},"required":["a"]}}""".Replace("N", i.ToString())));
		const string thinking = """{"type": "adaptive"}""";
		const string outputConfig = """{"effort":"high"}""";
		const string contextManagement = """{"edits":[{"type":"clear_tool_uses_20250919"}]}""";
		const string image = """{"type":"image","source":{"type":"base64","media_type":"image/png","data":"iVBORw0KGgo="}}""";
		var body = $$"""
			{"model":"api:deepseek-v4-flash","max_tokens":32000,"stream":false,"metadata":{"user_id":"{\"device_id\":\"abc\"}"},"thinking":{{thinking}},"output_config":{{outputConfig}},"context_management":{{contextManagement}},"messages":[{"role":"user","content":[{{image}},{"type":"text","text":"look"}]}],"tools":[{{tools}}]}
			""";

		var seen = await ForwardAsync(body);

		var json = seen.BodyJson!;
		Assert.Equal("deepseek/deepseek-v4.1-flash-1017", (string)json["model"]!);
		Assert.Null(json["metadata"]);
		var text = seen.BodyText;
		foreach (var member in new[] { thinking, outputConfig, contextManagement, image, "[" + tools + "]" })
			Assert.Contains(member, text);
		Assert.DoesNotContain("device_id", text);
	}

	[Fact]
	public async Task TC_AM_48_A_metadata_with_other_members_keeps_them_and_a_body_without_metadata_is_unchanged()
	{
		var kept = await ForwardAsync("""{"model":"api:x","metadata":{"user_id":"u","tag":"t"},"max_tokens":1,"messages":[]}""");
		Assert.Equal("""{"model":"deepseek/deepseek-v4.1-flash-1017","metadata":{"tag":"t"},"max_tokens":1,"messages":[]}""", kept.BodyText);

		_env.UpstreamA.Script = ctx => ctx.JsonAsync(200, OkMessage);
		using var second = await _env.PostAsync(_env.ModelAId, """{"max_tokens":1,"model":"api:x","messages":[]}""");
		Assert.Equal("""{"max_tokens":1,"model":"deepseek/deepseek-v4.1-flash-1017","messages":[]}""", _env.UpstreamA.Requests[1].BodyText);
	}

	// ---- TC.AM.49 ----

	[Fact]
	public async Task TC_AM_49_Client_authentication_is_replaced_by_the_stored_key_and_the_other_headers_are_forwarded()
	{
		_env.UpstreamA.Script = ctx => ctx.JsonAsync(200, OkMessage, headers: ("Set-Cookie", "session=1; Path=/"));
		var seen = await ForwardAsync(GatewayTestEnv.CliBody(), r =>
		{
			r.Headers.TryAddWithoutValidation("x-api-key", "client-x-api-key");
			r.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
			r.Headers.TryAddWithoutValidation("anthropic-beta", "claude-code-20250219,interleaved-thinking-2025-05-14");
			r.Headers.TryAddWithoutValidation("User-Agent", "claude-cli/2.1.0 (external, cli)");
			r.Headers.TryAddWithoutValidation("X-Stainless-Lang", "js");
			r.Headers.TryAddWithoutValidation("x-app", "cli");
		});

		Assert.Equal("Bearer " + GatewayTestEnv.TestKey, seen.Header("Authorization"));
		Assert.Equal(GatewayTestEnv.TestKey, seen.Header("x-api-key"));
		Assert.DoesNotContain(_env.GatewayToken, string.Join("|", seen.Headers.Values));
		Assert.DoesNotContain("client-x-api-key", string.Join("|", seen.Headers.Values));
		Assert.Equal("2023-06-01", seen.Header("anthropic-version"));
		Assert.Equal("claude-code-20250219,interleaved-thinking-2025-05-14", seen.Header("anthropic-beta"));
		Assert.Equal("claude-cli/2.1.0 (external, cli)", seen.Header("User-Agent"));
		Assert.Equal("js", seen.Header("X-Stainless-Lang"));
		Assert.Equal("cli", seen.Header("x-app"));
		Assert.Equal($"127.0.0.1:{_env.UpstreamA.Port}", seen.Header("Host"));
		Assert.Null(seen.Header("Origin"));
		Assert.Equal(Encoding.UTF8.GetByteCount(seen.BodyText).ToString(), seen.Header("Content-Length"));
	}

	[Fact]
	public async Task TC_AM_49_Set_cookie_is_dropped_from_the_response()
	{
		_env.UpstreamA.Script = ctx => ctx.JsonAsync(200, OkMessage, headers: [("Set-Cookie", "session=1; Path=/"), ("X-Provider", "p")]);
		using var response = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody());
		Assert.False(response.Headers.Contains("Set-Cookie"));
		Assert.Equal("p", response.Headers.GetValues("X-Provider").Single());
	}

	// ---- TC.AM.50 ----

	[Fact]
	public async Task TC_AM_50_The_recorded_stream_comes_back_byte_equal_and_in_order()
	{
		var recorded = TranslationFixtures.Cli("R3-tool-use.response.sse").Replace("\r\n", "\n");
		_env.UpstreamA.Script = ctx => ctx.StreamAsync(Enumerable.Range(0, (recorded.Length + 299) / 300).Select(i => recorded.Substring(i * 300, Math.Min(300, recorded.Length - i * 300))));
		using var response = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(stream: true));

		Assert.Equal(recorded, await response.Content.ReadAsStringAsync());
	}

	[Fact]
	public async Task TC_AM_50_The_first_event_reaches_the_client_before_the_upstream_finishes()
	{
		var release = new TaskCompletionSource();
		// a slow fake: one event now, the rest only when the test lets it
		_env.UpstreamA.Script = ctx => ctx.StreamAsync(SlowEvents(release.Task));

		using var response = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(stream: true), completion: HttpCompletionOption.ResponseHeadersRead);
		await using var stream = await response.Content.ReadAsStreamAsync();
		var buffer = new byte[512];
		var read = await stream.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Contains("message_start", Encoding.UTF8.GetString(buffer, 0, read));
		Assert.False(release.Task.IsCompleted);
		release.SetResult();
	}

	private static IEnumerable<string> SlowEvents(Task release)
	{
		yield return "event: message_start\ndata: {\"type\":\"message_start\"}\n\n";
		release.Wait(TimeSpan.FromSeconds(10));
		yield return "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n";
	}

	[Fact]
	public async Task TC_AM_50_Gzip_from_the_upstream_is_decoded_and_Content_Encoding_is_not_forwarded()
	{
		_env.UpstreamA.Script = ctx => ctx.GzipAsync(200, OkMessage, "application/json");
		using var response = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody());

		Assert.False(response.Content.Headers.ContentEncoding.Any());
		Assert.Equal(OkMessage, await response.Content.ReadAsStringAsync());
	}

	// ---- TC.AM.51 ----

	[Fact]
	public async Task TC_AM_51_A_json_answer_is_returned_unchanged()
	{
		using var response = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody());
		Assert.Equal(OkMessage, await response.Content.ReadAsStringAsync());
		Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
	}

	[Theory]
	[InlineData(400, """{"type":"error","error":{"type":"invalid_request_error","message":"bad"}}""")]
	[InlineData(429, """{"type":"error","error":{"type":"rate_limit_error","message":"slow down"}}""")]
	[InlineData(529, """{"type":"error","error":{"type":"overloaded_error","message":"busy"}}""")]
	public async Task TC_AM_51_Provider_errors_are_forwarded_with_status_and_body(int status, string body)
	{
		_env.UpstreamA.Script = ctx => ctx.JsonAsync(status, body, headers: status == 429 ? [("Retry-After", "7")] : []);
		using var response = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody());

		Assert.Equal(status, (int)response.StatusCode);
		Assert.Equal(body, await response.Content.ReadAsStringAsync());
		if (status == 429)
			Assert.Equal("7", response.Headers.GetValues("Retry-After").Single());
	}

	[Fact]
	public async Task TC_AM_51_A_401_becomes_the_stated_message_in_Anthropics_shape()
	{
		_env.UpstreamA.Script = ctx => ctx.JsonAsync(401, """{"error":{"message":"Invalid API key sk-test-0123456789"}}""");
		using var response = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody());

		Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
		var text = await response.Content.ReadAsStringAsync();
		var json = JsonNode.Parse(text)!;
		Assert.Equal("authentication_error", (string)json["error"]!["type"]!);
		Assert.Equal("API model 'DeepSeek V4 Flash': the provider rejected the key. Check it in Settings > API Models.", (string)json["error"]!["message"]!);
		Assert.DoesNotContain(GatewayTestEnv.TestKey, text);
	}
}
