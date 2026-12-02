using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Gateway;

/// <summary>TC.AM.25 and TC.AM.26 (FR.34.8): the Test button's outcomes, through the gateway code path, with fake upstreams A and B.</summary>
public sealed class ApiModelTesterTests : IDisposable
{
	private const string TextAnswer = """{"id":"msg_1","type":"message","role":"assistant","content":[{"type":"text","text":"OK"}],"stop_reason":"end_turn","usage":{"input_tokens":1,"output_tokens":1}}""";
	private const string ToolAnswer = """{"id":"msg_2","type":"message","role":"assistant","content":[{"type":"tool_use","id":"toolu_1","name":"get_current_time","input":{}}],"stop_reason":"tool_use","usage":{"input_tokens":1,"output_tokens":1}}""";

	private readonly GatewayTestEnv _env = new();

	public void Dispose() => _env.Dispose();

	private ApiModelTester Tester(GatewayTestEnv? env = null) => new((env ?? _env).Gateway, (env ?? _env).Keys);

	private static ApiModelDefinition Definition(string url = "https://upstream-a.test/anthropic", ApiModelType type = ApiModelType.Anthropic) => new()
	{
		Id = string.Empty,
		DisplayName = "Under test",
		EndpointUrl = url,
		ModelName = "provider/under-test",
		ApiKeyName = GatewayTestEnv.KeyName,
		Type = type,
		Tier = 1,
	};

	private static bool HasTools(FakeUpstreamRequest request) => request.BodyJson!["tools"] != null;

	private async Task<ApiModelTestResult> RunAsync(ApiModelDefinition? model = null)
	{
		var definition = model ?? Definition();
		var before = (definition.Type, definition.EndpointUrl, definition.TypeSetByUser);
		var result = await Tester().TestAsync(definition, CancellationToken.None);

		Assert.Equal(before, (definition.Type, definition.EndpointUrl, definition.TypeSetByUser)); // Test only reports
		Assert.True(result.Elapsed > TimeSpan.Zero);
		Assert.DoesNotContain(GatewayTestEnv.TestKey, result.Detail);
		return result;
	}

	[Fact]
	public async Task TC_AM_25_Calls_tools()
	{
		_env.UpstreamA.Script = ctx => ctx.JsonAsync(200, HasTools(ctx.Request) ? ToolAnswer : TextAnswer);
		var result = await RunAsync();

		Assert.Equal(ApiModelTestOutcome.CallsTools, result.Outcome);
		Assert.Equal(2, _env.UpstreamA.Requests.Count);
		Assert.Equal(1, (int)_env.UpstreamA.Requests[0].BodyJson!["max_tokens"]!);
	}

	[Fact]
	public async Task TC_AM_25_Answers_but_no_tool_call()
	{
		_env.UpstreamA.Script = ctx => ctx.JsonAsync(200, TextAnswer);

		Assert.Equal(ApiModelTestOutcome.AnswersButNoToolCall, (await RunAsync()).Outcome);
	}

	[Theory]
	[InlineData(401)]
	[InlineData(403)]
	public async Task TC_AM_25_Key_rejected(int status)
	{
		_env.UpstreamA.Script = ctx => ctx.JsonAsync(status, """{"error":{"message":"no"}}""");

		Assert.Equal(ApiModelTestOutcome.KeyRejected, (await RunAsync()).Outcome);
		Assert.Single(_env.UpstreamA.Requests);
	}

	[Theory]
	[InlineData(404, """{"error":{"message":"model not found"}}""")]
	[InlineData(400, """{"error":{"message":"deepseek/nope is not a valid model ID"}}""")]
	public async Task TC_AM_25_Model_unknown(int status, string body)
	{
		_env.UpstreamA.Script = ctx => ctx.JsonAsync(status, body);

		Assert.Equal(ApiModelTestOutcome.ModelUnknown, (await RunAsync()).Outcome);
	}

	[Fact]
	public async Task TC_AM_25_Reachable_when_the_probe_fails_with_another_error()
	{
		_env.UpstreamA.Script = ctx => HasTools(ctx.Request) ? ctx.JsonAsync(400, """{"error":{"message":"tools unsupported"}}""") : ctx.JsonAsync(200, TextAnswer);
		var result = await RunAsync();

		Assert.Equal(ApiModelTestOutcome.Reachable, result.Outcome);
		Assert.Contains("400", result.Detail);
	}

	[Fact]
	public async Task TC_AM_25_Unreachable_when_the_connection_is_refused()
	{
		int deadPort;
		using (var dead = new FakeUpstream())
			deadPort = dead.Port;
		_env.Factory.Route("dead.test", deadPort);
		var result = await RunAsync(Definition("https://dead.test/anthropic"));

		Assert.Equal(ApiModelTestOutcome.Unreachable, result.Outcome);
		Assert.Contains("connection failed", result.Detail);
	}

	[Fact]
	public async Task TC_AM_25_Unreachable_on_a_timeout()
	{
		using var env = new GatewayTestEnv(idleTimeout: TimeSpan.FromSeconds(1));
		using var stop = new CancellationTokenSource();
		env.UpstreamA.Script = ctx => ctx.HangAsync(stop.Token);
		var result = await Tester(env).TestAsync(Definition(), CancellationToken.None);
		stop.Cancel();

		Assert.Equal(ApiModelTestOutcome.Unreachable, result.Outcome);
		Assert.Contains("timed out", result.Detail);
	}

	[Fact]
	public async Task TC_AM_25_A_missing_key_is_reported_without_a_request()
	{
		var model = Definition();
		model.ApiKeyName = "gone";
		var result = await RunAsync(model);

		Assert.Equal(ApiModelTestOutcome.KeyRejected, result.Outcome);
		Assert.Empty(_env.UpstreamA.Requests);
	}

	[Fact]
	public async Task TC_AM_26_The_upstream_sees_the_provider_key_the_replaced_model_name_and_no_user_id()
	{
		_env.UpstreamA.Script = ctx => ctx.JsonAsync(200, HasTools(ctx.Request) ? ToolAnswer : TextAnswer);
		await RunAsync();

		foreach (var seen in _env.UpstreamA.Requests)
		{
			Assert.Equal("Bearer " + GatewayTestEnv.TestKey, seen.Header("Authorization"));
			Assert.Equal(GatewayTestEnv.TestKey, seen.Header("x-api-key"));
			Assert.Equal("provider/under-test", (string)seen.BodyJson!["model"]!);
			Assert.DoesNotContain("user_id", seen.BodyText);
		}
	}

	[Fact]
	public async Task TC_AM_26_A_translated_test_is_seen_by_upstream_B_as_chat_completions()
	{
		_env.UpstreamB.Script = ctx => ctx.JsonAsync(200, HasTools(ctx.Request)
			? """{"id":"gen-1","model":"m","choices":[{"index":0,"finish_reason":"tool_calls","message":{"role":"assistant","content":null,"tool_calls":[{"id":"call_1","type":"function","function":{"name":"get_current_time","arguments":"{}"}}]}}],"usage":{"prompt_tokens":3,"completion_tokens":2}}"""
			: """{"id":"gen-2","model":"m","choices":[{"index":0,"finish_reason":"stop","message":{"role":"assistant","content":"OK"}}],"usage":{"prompt_tokens":3,"completion_tokens":1}}""");
		var result = await RunAsync(Definition("https://upstream-b.test/v1/chat/completions", ApiModelType.OpenAI));

		Assert.Equal(ApiModelTestOutcome.CallsTools, result.Outcome);
		Assert.All(_env.UpstreamB.Requests, r =>
		{
			Assert.Equal("/v1/chat/completions", r.PathAndQuery);
			Assert.Equal("provider/under-test", (string)r.BodyJson!["model"]!);
			Assert.NotNull(r.BodyJson!["messages"]);
		});
		Assert.NotNull(_env.UpstreamB.Requests[1].BodyJson!["tools"]);
	}
}
