using Microsoft.Extensions.DependencyInjection;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Models.Turns;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.UsageTracking;

/// <summary>TC.AM.96: fetch on a human-prompt send (FR.34.32) through both send paths.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ProviderUsageSendHookTests : IDisposable
{
	private readonly UsageEnv _env = new();
	private readonly ISessionTurnService _turns = ProxyFake<ISessionTurnService>.Create(out _);
	private readonly ITurnEngine _engine = ProxyFake<ITurnEngine>.Create(out _);
	private readonly SessionSendService _sessionSend;
	private readonly TurnSendService _turnSend;

	private static readonly TurnSettings Settings = new(null, null, null, null, ModelRoute.Anthropic, false, false, null, null);

	public ProviderUsageSendHookTests()
	{
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 200, UsageEnv.VeniceBody(40, 10));
		_env.Keys.Respond(UsageEnv.OpenRouterKeyUrlPart, 200, UsageEnv.OpenRouterKeyBody(10m, 1m, 2m));
		_sessionSend = new SessionSendService(_turns, _env.Registry, _env.Service);
		_turnSend    = new TurnSendService(_engine, _env.Registry, _env.Service);
	}

	public void Dispose() => _env.Dispose();

	private async Task WaitForRequests(int expected) =>
		Assert.True(await UsageEnv.Eventually(() => _env.Keys.Count(UsageEnv.VeniceUrlPart) >= expected), $"expected {expected} Venice GET(s), saw {_env.Keys.Count(UsageEnv.VeniceUrlPart)}");

	[Fact]
	public async Task TC_AM_96_SessionSend_OnATrackedSession_FetchesAtOnce_AndEverySendRefetches_EvenInsideTheCache()
	{
		var node = _env.AddNode("n1", UsageEnv.Venice);

		_sessionSend.Send(node, "hello", options: null);
		await WaitForRequests(1);
		await _env.Get();                       // the first fetch has finished and is cached for five minutes

		_sessionSend.Send(node, "again", options: null);
		await WaitForRequests(2);               // the send invalidated the cache
	}

	[Fact]
	public async Task TC_AM_96_TheWpfSendPath_DoesTheSameThroughTheSharedService()
	{
		var node = _env.AddNode("n1", UsageEnv.Venice);

		_turnSend.Send(node, "hello", Settings, clientRequestId: null);
		await WaitForRequests(1);
		await _env.Get();

		_turnSend.Send(node, "again", Settings, clientRequestId: null);
		await WaitForRequests(2);
	}

	[Fact]
	public async Task TC_AM_96_TheStoredModelDecides_NotThePerTurnSettings()
	{
		var venice = _env.AddNode("n-venice", UsageEnv.Venice);
		var claude = _env.AddNode("n-claude", "claude-opus-5-5");

		// A temporary reply on another model does not make a Claude session a tracked one, nor a tracked one an untracked one.
		_turnSend.Send(claude, "hi", Settings with { ModelId = UsageEnv.Venice }, clientRequestId: null);
		await Task.Delay(300);
		Assert.Empty(_env.Keys.Requests);

		_turnSend.Send(venice, "hi", Settings with { ModelId = "claude-opus-5-5" }, clientRequestId: null);
		await WaitForRequests(1);
	}

	[Fact]
	public async Task TC_AM_96_TheStoredModelId_IsMatchedCaseInsensitively()
	{
		var node = _env.AddNode("n1", "API:VENICE-4");

		_sessionSend.Send(node, "hello", options: null);

		await WaitForRequests(1);
	}

	[Theory]
	[InlineData("claude-opus-5-5")]
	[InlineData("default")]
	[InlineData(null)]
	[InlineData("api:local-x")]      // an API model on an untracked host
	[InlineData("api:gone")]         // a model that no longer exists
	public async Task TC_AM_96_ASendOnAnyOtherSession_CallsNoProvider(string? modelId)
	{
		var node = _env.AddNode("n1", modelId);

		_sessionSend.Send(node, "hello", options: null);
		_turnSend.Send(node, "hello", Settings, clientRequestId: null);
		await Task.Delay(300);

		Assert.Empty(_env.Keys.Requests);
	}

	[Fact]
	public async Task TC_AM_96_ASendOnAnUnknownNode_DoesNothing()
	{
		var node = new SessionNodeModel { NodeId = "unregistered", Name = "unregistered", FileName = "unregistered.txt", ModelId = UsageEnv.Venice };

		_sessionSend.Send(node, "hello", options: null);
		await Task.Delay(300);

		Assert.Empty(_env.Keys.Requests);
	}

	[Fact]
	public async Task TC_AM_96_TwoSendsInARow_NeverOverlapTwoFetchesOfOneModel()
	{
		var node = _env.AddNode("n1", UsageEnv.Venice);
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var inFlight = 0;
		var peak = 0;
		var counted = 0;
		_env.Keys.Handler = (_, url) =>
		{
			var now = Interlocked.Increment(ref inFlight);
			InterlockedMax(ref peak, now);
			Interlocked.Increment(ref counted);
			gate.Task.Wait(TimeSpan.FromSeconds(5));
			Interlocked.Decrement(ref inFlight);
			return new ApiKeyStoreResponse(200, UsageEnv.VeniceBody(40, 10));
		};

		_sessionSend.Send(node, "one", options: null);
		_sessionSend.Send(node, "two", options: null);
		_ = _env.Service.GetAsync(UsageEnv.Venice, CancellationToken.None);
		await UsageEnv.Eventually(() => Volatile.Read(ref counted) >= 1);
		await Task.Delay(200);                  // a second, overlapping fetch would have started by now
		gate.SetResult();
		await _env.Get();

		Assert.Equal(1, Volatile.Read(ref peak));
		Assert.Equal(1, Volatile.Read(ref counted));
	}

	private static void InterlockedMax(ref int target, int value)
	{
		int current;
		while (value > (current = Volatile.Read(ref target)))
		{
			if (Interlocked.CompareExchange(ref target, value, current) == current)
				return;
		}
	}

	[Fact]
	public async Task TC_AM_96_TheDaemonHostRegistrations_InjectTheSharedServiceIntoBothSendServices()
	{
		// The registrations of DaemonHost (optional constructor parameter, concrete singleton by factory).
		var services = new ServiceCollection();
		services.AddSingleton(_turns);
		services.AddSingleton(_engine);
		services.AddSingleton(_env.Registry);
		services.AddSingleton(_env.Settings);
		services.AddSingleton<IApiKeyStore>(_env.Keys);
		services.AddSingleton<IApiModelRegistry>(_env.Models);
		services.AddSingleton<ProviderUsageService>(sp => new ProviderUsageService(
			sp.GetRequiredService<IApiKeyStore>(),
			sp.GetRequiredService<IApiModelRegistry>(),
			sp.GetRequiredService<ISessionRegistry>(),
			sp.GetRequiredService<ISessionModelSettings>()));
		services.AddSingleton<IEngineUsageSource>(sp => sp.GetRequiredService<ProviderUsageService>());
		services.AddSingleton<ISessionSendService, SessionSendService>();
		services.AddSingleton<ITurnSendService, TurnSendService>();
		using var provider = services.BuildServiceProvider();
		var node = _env.AddNode("n1", UsageEnv.Venice);

		provider.GetRequiredService<ISessionSendService>().Send(node, "hello", options: null);
		await WaitForRequests(1);

		provider.GetRequiredService<ITurnSendService>().Send(node, "hello", Settings, clientRequestId: null);
		await WaitForRequests(2);
	}
}

/// <summary>TC.AM.97: the five-minute poll, failed reads and a rejected key (FR.34.32, FR.18.5, FR.18.6).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ProviderUsagePollTests : IDisposable
{
	private readonly UsageEnv _env = new();
	private readonly ISessionTurnService _turns = ProxyFake<ISessionTurnService>.Create(out _);
	private readonly SessionSendService _send;

	public ProviderUsagePollTests()
	{
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 200, UsageEnv.VeniceBody(40, 10));
		_env.Keys.Respond(UsageEnv.OpenRouterKeyUrlPart, 200, UsageEnv.OpenRouterKeyBody(10m, 1m, 2m));
		_send = new SessionSendService(_turns, _env.Registry, _env.Service);
	}

	public void Dispose() => _env.Dispose();

	private int Venice => _env.Keys.Count(UsageEnv.VeniceUrlPart);

	private async Task SendAndSettle(SessionNodeModel node)
	{
		_send.Send(node, "go", options: null);
		Assert.True(await UsageEnv.Eventually(() => Venice >= 1));
		await _env.Get();
	}

	[Fact]
	public async Task TC_AM_97_ARunningTrackedSession_IsPolledEveryFiveMinutes()
	{
		var node = _env.AddNode("n1", UsageEnv.Venice, running: true);
		_env.Service.Start();
		await SendAndSettle(node);
		var before = Venice;

		_env.Clock.Advance(Constants.ApiModels.Usage.PollInterval);
		Assert.True(await UsageEnv.Eventually(() => Venice == before + 1));
		await _env.Get();

		_env.Clock.Advance(Constants.ApiModels.Usage.PollInterval);
		Assert.True(await UsageEnv.Eventually(() => Venice == before + 2));
	}

	[Fact]
	public async Task TC_AM_97_NothingIsPolled_BeforeTheIntervalHasPassed()
	{
		var node = _env.AddNode("n1", UsageEnv.Venice, running: true);
		_env.Service.Start();
		await SendAndSettle(node);
		var before = Venice;

		_env.Clock.Advance(Constants.ApiModels.Usage.PollInterval - TimeSpan.FromSeconds(10));
		await Task.Delay(300);

		Assert.Equal(before, Venice);
	}

	[Fact]
	public async Task TC_AM_97_AnIdleSession_IsNotPolled()
	{
		var node = _env.AddNode("n1", UsageEnv.Venice, running: true);
		_env.Service.Start();
		await SendAndSettle(node);
		var before = Venice;
		_env.SetRunning("n1", false);

		_env.Clock.Advance(Constants.ApiModels.Usage.PollInterval);
		await Task.Delay(300);

		Assert.Equal(before, Venice);

		// ... and it is polled again once it runs again.
		_env.SetRunning("n1", true);
		_env.Clock.Advance(Constants.ApiModels.Usage.PollInterval);
		Assert.True(await UsageEnv.Eventually(() => Venice == before + 1));
	}

	[Fact]
	public async Task TC_AM_97_AnUntrackedProvider_IsNeverPolled_AndMakesNoCall()
	{
		var node = _env.AddNode("n1", UsageEnv.Untracked, running: true);
		_env.Service.Start();

		_send.Send(node, "go", options: null);
		_env.Clock.Advance(Constants.ApiModels.Usage.PollInterval);
		_env.Clock.Advance(Constants.ApiModels.Usage.PollInterval);
		await Task.Delay(300);

		Assert.Empty(_env.Keys.Requests);
	}

	[Fact]
	public async Task TC_AM_97_ASessionWhoseStoredModelChangedToClaude_LeavesThePoll()
	{
		var node = _env.AddNode("n1", UsageEnv.Venice, running: true);
		_env.Service.Start();
		await SendAndSettle(node);
		var before = Venice;
		node.ModelId = "claude-opus-5-5";

		_env.Clock.Advance(Constants.ApiModels.Usage.PollInterval);
		await Task.Delay(300);

		Assert.Equal(before, Venice);
	}

	[Fact]
	public async Task TC_AM_97_AFailedRead_KeepsTheLastReading()
	{
		var first = await _env.Get();
		_env.Keys.Reset();
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 503, "upstream down");
		_env.Stale();

		var failed = await _env.Get();

		Assert.Equal(UsageState.Ok, failed.State);
		Assert.Equal(first.SevenDay, failed.SevenDay);
		Assert.Equal(first.FiveHour, failed.FiveHour);
		Assert.Equal(first.FetchedAtUtc, failed.FetchedAtUtc);   // the old reading, not a new one
	}

	[Fact]
	public async Task TC_AM_97_AReadThatThrows_AChangedShape_AndATransportFailure_AllKeepTheLastReading()
	{
		var first = await _env.Get();

		foreach (var response in new[]
		{
			new ApiKeyStoreResponse(-1, null),                       // a transport failure / no key
			new ApiKeyStoreResponse(200, "not json"),                // a body that does not parse
			new ApiKeyStoreResponse(200, "{\"other\":1}"),           // a changed shape: no "data"
		})
		{
			_env.Keys.Reset();
			_env.Keys.Handler = (_, _) => response;
			_env.Stale();

			var result = await _env.Get();

			Assert.Equal(UsageState.Ok, result.State);
			Assert.Equal(first.SevenDay, result.SevenDay);
		}
	}

	[Fact]
	public async Task TC_AM_97_AFailedFirstRead_IsUnavailable_NotPending_AndIsRetriedAfterAMinute()
	{
		_env.Keys.Reset();
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 500, null);

		var failed = await _env.Get();
		Assert.Equal(UsageState.Unavailable, failed.State);
		Assert.Null(failed.FiveHour);
		var requests = Venice;

		await _env.Get();                                    // still inside the failure retry window: no new call
		Assert.Equal(requests, Venice);

		_env.Keys.Reset();
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 200, UsageEnv.VeniceBody(40, 10));
		_env.Clock.Advance(Constants.ApiModels.Usage.FailureRetry + TimeSpan.FromSeconds(1));
		var recovered = await _env.Get();

		Assert.Equal(UsageState.Ok, recovered.State);
	}

	[Fact]
	public async Task TC_AM_97_A401_FreezesTheEarlierReading_AndStopsAllRetries()
	{
		var node = _env.AddNode("n1", UsageEnv.Venice, running: true);
		_env.Service.Start();
		var first = await _env.Get();
		_env.Keys.Reset();
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 401, "{\"error\":\"invalid key\"}");
		_env.Stale();
		await _env.Get();                                   // this read is rejected
		var requests = Venice;

		// The key is valid again, but the daemon run no longer asks: Get, send, and the poll are all silent.
		_env.Keys.Reset();
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 200, UsageEnv.VeniceBody(5, 1));
		_env.Stale();
		var frozen = await _env.Get();
		_send.Send(node, "go", options: null);
		_env.Clock.Advance(Constants.ApiModels.Usage.PollInterval);
		await Task.Delay(300);

		Assert.Equal(requests, Venice);
		Assert.Equal(first.SevenDay, frozen.SevenDay);       // the earlier reading is still returned
		Assert.Equal(first.FiveHour, frozen.FiveHour);
	}

	[Fact]
	public async Task TC_AM_97_A401_WithoutAnEarlierReading_IsUnauthorized()
	{
		_env.Keys.Reset();
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 401, null);

		var result = await _env.Get();

		Assert.Equal(UsageState.Unauthorized, result.State);
		Assert.Null(result.FiveHour);
		Assert.Null(result.SevenDay);
		Assert.Equal("api", result.Engine);
	}

	[Fact]
	public async Task TC_AM_97_AnOpenRouterCredits401_IsAlsoUnauthorized()
	{
		_env.Keys.Reset();
		_env.Keys.Respond(UsageEnv.OpenRouterKeyUrlPart, 200, UsageEnv.OpenRouterKeyBody(null, 1m, 2m));
		_env.Keys.Respond(UsageEnv.OpenRouterCreditsUrlPart, 401, null);

		var result = await _env.Get(UsageEnv.OpenRouter);

		Assert.Equal(UsageState.Unauthorized, result.State);
	}

	[Fact]
	public async Task TC_AM_97_TheCacheHoldsForTheInterval_SoAGetDoesNotRefetch()
	{
		await _env.Get();
		await _env.Get();
		_env.Clock.Advance(TimeSpan.FromMinutes(4));
		await _env.Get();

		Assert.Equal(1, Venice);
	}
}
