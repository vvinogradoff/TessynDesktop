using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Routing;

/// <summary>
/// TC.AM.39 (FR.34.13): a streaming process is stopped and started again on the next turn when the resolved route changed. The real
/// streaming manager and launcher over the fake <c>claude</c> (persistent mode).
/// </summary>
/// <remarks>Created by Claude</remarks>
[Collection(TessynDesktop.Tests.Support.ProcessSpawnCollection.Name)]
public sealed class ApiRouteStreamingTests : IDisposable
{
	private const string NodeId = "node-1";

	private readonly ApiRouteEnv _env = new();
	private readonly FakeClaudeCli _cli = new();
	private readonly RecordingTokenRegistry _tokens = new();
	private readonly ClaudeStreamingSessionManager _sut;
	private readonly List<string> _exited = [];

	public ApiRouteStreamingTests()
	{
		_sut = new ClaudeStreamingSessionManager(
			new ClaudeProcessLauncher(_env.Settings, _tokens, new Lazy<IAgentMcpServer>(() => _env.Listener)));
		_sut.ProcessExited += id => { lock (_exited) _exited.Add(id); };
	}

	public void Dispose()
	{
		_sut.TerminateAll();
		// The fake's processes hold files in its folder for a moment after the kill; the env and the fake retry their folder delete (ISSUE.017).
		_env.Dispose();
		_cli.Dispose();
	}

	private StreamingSpawnParams Params(ModelRoute route, string? model = null) =>
		new(_cli.Dir, _cli.ClaudePath, null, null, model, null, null, route, false, false);

	private ModelRoute Api() => _env.Resolver.Resolve(ApiRouteEnv.ModelId).Route!;

	private async Task SendOneTurn()
	{
		using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
		await _sut.SendTurnAsync(NodeId, "hello", cts.Token);
	}

	[Fact]
	public async Task TC_AM_39_claude_to_api_to_another_api_to_local_each_restart_the_process_and_the_same_route_does_not()
	{
		// Claude.
		Assert.True(_sut.EnsureStarted(NodeId, Params(ModelRoute.Anthropic, "claude-sonnet-5-5"), _ => { }));
		await _cli.WaitForRunsAsync(1);
		await SendOneTurn();
		Assert.False(_sut.EnsureStarted(NodeId, Params(ModelRoute.Anthropic, "claude-sonnet-5-5"), _ => { }));
		Assert.Single(_cli.Runs());

		// Claude -> API.
		Assert.True(_sut.EnsureStarted(NodeId, Params(Api(), ApiRouteEnv.ModelId), _ => { }));
		var runs = await _cli.WaitForRunsAsync(2);
		Assert.Contains("api:deepseek-v4-flash", runs[1].Record.EnvOrNull("ANTHROPIC_BASE_URL"));
		Assert.Equal(ModelRouteKind.Api, _sut.GetRoute(NodeId)!.Kind);
		Assert.False(_sut.EnsureStarted(NodeId, Params(Api(), ApiRouteEnv.ModelId), _ => { }));
		Assert.Equal(2, _cli.Runs().Count);
		var firstApiToken = Assert.Single(_tokens.Minted).Token;
		Assert.Equal(firstApiToken, runs[1].Record.EnvOrNull("ANTHROPIC_AUTH_TOKEN"));

		// API -> another API model.
		var other = _env.Registry.Save(new ApiModelDefinition
		{
			DisplayName = "Other", EndpointUrl = "https://openrouter.ai/api/v1", ModelName = "x/y", ApiKeyName = ApiRouteEnv.KeyName, Tier = 1,
		});
		Assert.True(_sut.EnsureStarted(NodeId, Params(_env.Resolver.Resolve(other.Id).Route!, other.Id), _ => { }));
		runs = await _cli.WaitForRunsAsync(3);
		Assert.Contains(other.Id, runs[2].Record.EnvOrNull("ANTHROPIC_BASE_URL"));
		// The restart minted a new token and revoked the old one (FR.34.13).
		Assert.Equal(2, _tokens.Minted.Count);
		var secondToken = _tokens.Minted[1].Token;
		Assert.NotEqual(firstApiToken, secondToken);
		Assert.Equal(secondToken, runs[2].Record.EnvOrNull("ANTHROPIC_AUTH_TOKEN"));
		Assert.True(await _tokens.WaitRevokedAsync(firstApiToken), "the old process's token must be revoked");
		Assert.NotNull(_tokens.Validate(secondToken));

		// API -> local.
		Assert.True(_sut.EnsureStarted(NodeId, Params(ModelRoute.ForOllama("http://localhost:11434"), "gemma4:26b"), _ => { }));
		runs = await _cli.WaitForRunsAsync(4);
		Assert.Equal("http://localhost:11434", runs[3].Record.EnvOrNull("ANTHROPIC_BASE_URL"));
		Assert.True(await _tokens.WaitRevokedAsync(secondToken));

		// The process now alive answers the turn.
		await SendOneTurn();
	}

	[Fact]
	public async Task TC_AM_39_a_changed_definition_of_the_same_model_restarts_the_process()
	{
		Assert.True(_sut.EnsureStarted(NodeId, Params(Api(), ApiRouteEnv.ModelId), _ => { }));
		await _cli.WaitForRunsAsync(1);

		var changed = _env.Model.Clone();
		changed.ContextWindow = 200_000;
		_env.Registry.Save(changed);

		Assert.True(_sut.EnsureStarted(NodeId, Params(Api(), ApiRouteEnv.ModelId), _ => { }));
		var runs = await _cli.WaitForRunsAsync(2);
		Assert.Equal("200000", runs[1].Record.EnvOrNull("CLAUDE_CODE_AUTO_COMPACT_WINDOW"));
		Assert.Equal(2, _tokens.Minted.Count);
	}

	[Fact]
	public async Task TC_AM_39_the_engine_asks_whether_the_live_process_runs_on_a_route()
	{
		_sut.EnsureStarted(NodeId, Params(Api(), ApiRouteEnv.ModelId), _ => { });
		await _cli.WaitForRunsAsync(1);

		Assert.Equal(Api(), _sut.GetRoute(NodeId));
		Assert.True(_sut.IsAlive(NodeId));
		Assert.Null(_sut.GetRoute("another-node"));
	}

	[Fact]
	public async Task A_replaced_process_does_not_report_the_session_as_stopped_but_a_real_stop_does()
	{
		_sut.EnsureStarted(NodeId, Params(ModelRoute.Anthropic), _ => { });
		await _cli.WaitForRunsAsync(1);
		_sut.EnsureStarted(NodeId, Params(Api(), ApiRouteEnv.ModelId), _ => { });
		await _cli.WaitForRunsAsync(2);

		// Give the killed process time to end; it must not be reported, or the UI would unlock the selectors of a live session.
		await Task.Delay(1500);
		lock (_exited)
			Assert.Empty(_exited);
		Assert.True(_sut.IsAlive(NodeId));

		_sut.Stop(NodeId);
		var until = DateTime.UtcNow.AddSeconds(30);
		while (DateTime.UtcNow < until && _sut.IsAlive(NodeId))
			await Task.Delay(50);
		// ISSUE.017: wait for the exit report under a deadline, not a fixed 300 ms.
		while (DateTime.UtcNow < until)
		{
			lock (_exited)
				if (_exited.Count > 0)
					break;
			await Task.Delay(50);
		}

		lock (_exited)
			Assert.Equal([NodeId], _exited);
	}

	[Fact]
	public async Task The_gateway_token_of_a_stopped_streaming_process_is_revoked()
	{
		_sut.EnsureStarted(NodeId, Params(Api(), ApiRouteEnv.ModelId), _ => { });
		await _cli.WaitForRunsAsync(1);
		var token = Assert.Single(_tokens.Minted).Token;
		Assert.NotNull(_tokens.Validate(token));

		_sut.Stop(NodeId);

		Assert.True(await _tokens.WaitRevokedAsync(token));
	}
}
