using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Gateway;

/// <summary>TC.AM.40-47 (FR.34.14): token, Origin, paths, count_tokens, errors and disconnects on the real loopback listener, against fake upstream A.</summary>
public sealed class GatewayHttpTests : IDisposable
{
	private readonly GatewayTestEnv _env = new();

	public GatewayHttpTests()
	{
		_env.UpstreamA.Script = ctx => ctx.JsonAsync(200, """{"id":"msg_1","type":"message","role":"assistant","content":[{"type":"text","text":"ok"}],"stop_reason":"end_turn","usage":{"input_tokens":1,"output_tokens":1}}""");
	}

	public void Dispose() => _env.Dispose();

	private static async Task AssertAnthropicErrorAsync(HttpResponseMessage response, HttpStatusCode status, string errorType)
	{
		Assert.Equal(status, response.StatusCode);
		var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
		Assert.Equal("error", (string)json["type"]!);
		Assert.Equal(errorType, (string)json["error"]!["type"]!);
		Assert.False(string.IsNullOrWhiteSpace((string)json["error"]!["message"]!));
		Assert.StartsWith("req_", (string)json["request_id"]!);
	}

	// ---- TC.AM.41 ----

	[Fact]
	public async Task TC_AM_41_Bearer_and_x_api_key_both_authenticate()
	{
		using var viaBearer = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody());
		Assert.Equal(HttpStatusCode.OK, viaBearer.StatusCode);

		using var viaApiKey = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(), configure: r =>
		{
			r.Headers.Authorization = null;
			r.Headers.TryAddWithoutValidation("x-api-key", _env.GatewayToken);
		});
		Assert.Equal(HttpStatusCode.OK, viaApiKey.StatusCode);
	}

	[Fact]
	public async Task TC_AM_41_Missing_wrong_and_revoked_tokens_are_401_authentication_errors()
	{
		using var missing = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(), configure: r => r.Headers.Authorization = null);
		await AssertAnthropicErrorAsync(missing, HttpStatusCode.Unauthorized, "authentication_error");

		using var wrong = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(), bearer: "not-a-token");
		await AssertAnthropicErrorAsync(wrong, HttpStatusCode.Unauthorized, "authentication_error");

		// The session's AgentToken is a different credential and is not accepted.
		using var agentToken = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(), bearer: "agent-token-of-the-session");
		await AssertAnthropicErrorAsync(agentToken, HttpStatusCode.Unauthorized, "authentication_error");

		// TC.AM.40: a revoked token (the CLI process exited) gets 401.
		var token = _env.Tokens.Mint(GatewayTestEnv.NodeId, _env.ModelAId);
		using (var before = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(), bearer: token))
			Assert.Equal(HttpStatusCode.OK, before.StatusCode);
		_env.Tokens.Revoke(token);
		using var revoked = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(), bearer: token);
		await AssertAnthropicErrorAsync(revoked, HttpStatusCode.Unauthorized, "authentication_error");
	}

	[Fact]
	public async Task TC_AM_41_A_token_on_another_models_path_is_403_and_an_unknown_model_is_404()
	{
		using var otherModel = await _env.PostAsync(_env.ModelBId, GatewayTestEnv.CliBody(), bearer: _env.GatewayToken);
		await AssertAnthropicErrorAsync(otherModel, HttpStatusCode.Forbidden, "permission_error");

		var ghostToken = _env.Tokens.Mint(GatewayTestEnv.NodeId, "api:ghost");
		using var unknown = await _env.PostAsync("api:ghost", GatewayTestEnv.CliBody(), bearer: ghostToken);
		await AssertAnthropicErrorAsync(unknown, HttpStatusCode.NotFound, "not_found_error");
		Assert.Empty(_env.UpstreamA.Requests);
	}

	[Fact]
	public async Task TC_AM_41_A_token_is_checked_with_one_in_memory_lookup_per_request()
	{
		var before = _env.Tokens.Validations;
		using var response = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody());
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.Equal(before + 1, _env.Tokens.Validations);
	}

	[Fact]
	public async Task TC_AM_41_A_missing_key_is_401_with_the_stated_message()
	{
		var token = _env.Tokens.Mint(GatewayTestEnv.NodeId, _env.ModelNoKeyId);
		using var response = await _env.PostAsync(_env.ModelNoKeyId, GatewayTestEnv.CliBody(), bearer: token);
		await AssertAnthropicErrorAsync(response, HttpStatusCode.Unauthorized, "authentication_error");
		var message = (string)JsonNode.Parse(await response.Content.ReadAsStringAsync())!["error"]!["message"]!;
		Assert.Equal(string.Format(Constants.ApiModels.MissingKeyMessageFormat, "No Key", "gone"), message);
		Assert.Empty(_env.UpstreamA.Requests);
	}

	// ---- TC.AM.42 ----

	[Fact]
	public async Task TC_AM_42_Origin_header_is_refused_with_403_and_no_upstream_call()
	{
		using var browser = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(), configure: r => r.Headers.TryAddWithoutValidation("Origin", "http://evil.example"));
		await AssertAnthropicErrorAsync(browser, HttpStatusCode.Forbidden, "permission_error");
		Assert.Empty(_env.UpstreamA.Requests);

		using var cli = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody());
		Assert.Equal(HttpStatusCode.OK, cli.StatusCode);
		Assert.Single(_env.UpstreamA.Requests);
	}

	// ---- TC.AM.43 ----

	[Theory]
	[InlineData("api:deepseek-v4-flash")]
	[InlineData("api%3Adeepseek-v4-flash")]
	public async Task TC_AM_43_The_id_works_raw_and_percent_encoded_and_the_query_reaches_the_upstream(string segment)
	{
		using var response = await _env.PostAsync(segment, GatewayTestEnv.CliBody());
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		var seen = Assert.Single(_env.UpstreamA.Requests);
		Assert.Equal("/anthropic/v1/messages?beta=true", seen.PathAndQuery);
	}

	[Fact]
	public async Task TC_AM_43_Other_methods_and_paths_answer_in_Anthropics_error_shape()
	{
		using var get = await _env.SendAsync(new HttpRequestMessage(HttpMethod.Get, _env.BaseUrl(_env.ModelAId) + "/v1/messages"));
		await AssertAnthropicErrorAsync(get, HttpStatusCode.MethodNotAllowed, "invalid_request_error");

		using var unknownSub = await _env.PostAsync(_env.ModelAId, "{}", subPath: "/v1/complete");
		await AssertAnthropicErrorAsync(unknownSub, HttpStatusCode.NotFound, "not_found_error");

		// the /api-models/ test comes before the /mcp prefix test
		using var mcpLike = await _env.PostAsync(_env.ModelAId, "{}", subPath: "/mcp");
		await AssertAnthropicErrorAsync(mcpLike, HttpStatusCode.NotFound, "not_found_error");

		using var noId = await _env.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_env.Server.Port}/api-models/") { Content = new StringContent("{}") });
		await AssertAnthropicErrorAsync(noId, HttpStatusCode.NotFound, "not_found_error");

		using var emptyId = await _env.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_env.Server.Port}/api-models//v1/messages") { Content = new StringContent("{}") });
		Assert.Equal(HttpStatusCode.NotFound, emptyId.StatusCode);
		Assert.Empty(_env.UpstreamA.Requests);
	}

	[Fact]
	public async Task TC_AM_43_The_mcp_endpoint_still_answers_as_before()
	{
		using var response = await _env.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_env.Server.Port}/mcp")
		{
			Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"initialize"}"""),
		});
		Assert.Contains("Missing X-CMX-Token header", await response.Content.ReadAsStringAsync());
	}

	// ---- TC.AM.44 ----

	[Fact]
	public async Task TC_AM_44_count_tokens_is_answered_locally()
	{
		using var response = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(), subPath: "/v1/messages/count_tokens?beta=true");
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
		Assert.True((int)json["input_tokens"]! > 0);
		Assert.Empty(_env.UpstreamA.Requests);
	}

	// ---- TC.AM.46 ----

	[Fact]
	public async Task TC_AM_46_A_provider_that_cannot_be_reached_is_an_Anthropic_error_without_secrets()
	{
		_env.UpstreamA.Script = ctx => { ctx.Abort(); return Task.CompletedTask; };
		using var response = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody());
		await AssertAnthropicErrorAsync(response, HttpStatusCode.BadGateway, "api_error");
		var text = await response.Content.ReadAsStringAsync();
		Assert.DoesNotContain(GatewayTestEnv.TestKey, text);
		Assert.DoesNotContain(_env.GatewayToken, text);
		Assert.DoesNotContain("beta", text);
	}

	[Fact]
	public async Task TC_AM_46_An_error_inside_a_stream_is_an_event_error_with_a_request_id()
	{
		_env.UpstreamB.Script = ctx => ctx.StreamAsync(["data: {\"id\":\"gen-1\",\"model\":\"m\",\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":\"Hi\"}}]}\n\n"]);
		using var response = await _env.PostAsync(_env.ModelBId, GatewayTestEnv.CliBody(_env.ModelBId, stream: true), bearer: _env.GatewayTokenB);
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		var text = await response.Content.ReadAsStringAsync();
		Assert.Contains("event: error", text);
		Assert.DoesNotContain("event: message_stop", text);
		var data = text[(text.IndexOf("event: error", StringComparison.Ordinal))..];
		var json = JsonNode.Parse(data.Split("data: ")[1].Split('\n')[0])!;
		Assert.Equal("error", (string)json["type"]!);
		Assert.StartsWith("req_", (string)json["request_id"]!);
		Assert.DoesNotContain(GatewayTestEnv.TestKey, text);
	}

	// ---- TC.AM.47 ----

	[Fact]
	public async Task TC_AM_47_When_the_client_drops_the_upstream_request_is_cancelled()
	{
		_env.UpstreamA.Script = ctx => ctx.StreamForeverAsync(TimeSpan.FromMilliseconds(40));
		var response = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(stream: true), completion: HttpCompletionOption.ResponseHeadersRead);
		await _env.UpstreamA.FirstChunkSent.WaitAsync(TimeSpan.FromSeconds(5));
		var clock = System.Diagnostics.Stopwatch.StartNew();
		response.Dispose(); // Stop kills the CLI: its connection closes

		await _env.UpstreamA.ClientDisconnected.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1.5), $"the upstream request was cancelled after {clock.ElapsedMilliseconds} ms");
	}

	[Fact]
	public async Task TC_AM_47_Stop_of_the_server_cancels_every_open_gateway_request()
	{
		_env.UpstreamA.Script = ctx => ctx.StreamForeverAsync(TimeSpan.FromMilliseconds(40));
		using var response = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(stream: true), completion: HttpCompletionOption.ResponseHeadersRead);
		await _env.UpstreamA.FirstChunkSent.WaitAsync(TimeSpan.FromSeconds(5));

		_env.Server.Stop();

		await _env.UpstreamA.ClientDisconnected.WaitAsync(TimeSpan.FromSeconds(3));
	}

	[Fact]
	public async Task TC_AM_47_A_provider_that_goes_silent_ends_with_504_after_the_idle_timeout()
	{
		using var env = new GatewayTestEnv(idleTimeout: TimeSpan.FromSeconds(1));
		using var stop = new CancellationTokenSource();
		env.UpstreamA.Script = ctx => ctx.HangAsync(stop.Token);
		using var response = await env.PostAsync(env.ModelAId, GatewayTestEnv.CliBody());
		await AssertAnthropicErrorAsync(response, HttpStatusCode.GatewayTimeout, "timeout_error");
		stop.Cancel();
	}

	// ---- TC.AM.45 ----

	[Fact]
	public async Task TC_AM_45_With_HttpsProxy_set_the_provider_request_goes_through_the_proxy_and_without_it_direct()
	{
		using var proxy = new FakeUpstream();
		proxy.Script = ctx => ctx.JsonAsync(200, """{"id":"msg_p","type":"message","role":"assistant","content":[{"type":"text","text":"via proxy"}],"stop_reason":"end_turn","usage":{"input_tokens":1,"output_tokens":1}}""");
		var model = _env.Registry.Save(new ApiModelDefinition
		{
			DisplayName = "Local Anthropic",
			EndpointUrl = $"http://127.0.0.1:{_env.UpstreamA.Port}/anthropic",
			ModelName = "local/model",
			ApiKeyName = GatewayTestEnv.KeyName,
			Type = ApiModelType.Anthropic,
			Tier = 1,
		});
		var gateway = new ApiModelGateway(_env.Registry, _env.Keys, _env.Tokens, new ApiModelUpstreamClientFactory(), _env.Settings);
		ApiGatewayCall Call() => new(model, GatewayTestEnv.TestKey, ApiGatewayOperation.Messages, "?beta=true",
			System.Text.Encoding.UTF8.GetBytes(GatewayTestEnv.CliBody(model.Id)), [new("Content-Type", "application/json")]);

		_env.Settings.Settings.HttpsProxy = $"http://127.0.0.1:{proxy.Port}";
		var viaProxy = new BufferedGatewayWriter();
		await gateway.ProcessAsync(Call(), viaProxy, CancellationToken.None);
		Assert.Contains("via proxy", viaProxy.Body);
		Assert.Contains("/anthropic/v1/messages", Assert.Single(proxy.Requests).PathAndQuery);
		Assert.Empty(_env.UpstreamA.Requests);

		_env.Settings.Settings.HttpsProxy = string.Empty;
		var direct = new BufferedGatewayWriter();
		await gateway.ProcessAsync(Call(), direct, CancellationToken.None);
		Assert.Equal(200, direct.Status);
		Assert.Single(_env.UpstreamA.Requests);
		Assert.Single(proxy.Requests);
	}
}
