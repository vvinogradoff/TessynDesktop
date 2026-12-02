using System.Text.Json;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services;

namespace TessynDesktop.Tests.ApiModels.UsageTracking;

/// <summary>TC.AM.94: the <see cref="UsageWindowDto"/> wire (FR.34.31).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class UsageWindowWireTests
{
	private static readonly DateTimeOffset Resets = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

	[Fact]
	public void TC_AM_94_BothNewMembers_RoundTrip_InCamelCase()
	{
		var window = new UsageWindowDto(41.5, Resets, false, "Today", null, null, UsedUsd: 1.23m, IsCumulative: true);

		var json = JsonSerializer.Serialize(window, TdcpJsonOptions.Default);
		var back = JsonSerializer.Deserialize<UsageWindowDto>(json, TdcpJsonOptions.Default)!;

		Assert.Contains("\"usedUsd\":1.23", json);
		Assert.Contains("\"isCumulative\":true", json);
		Assert.Equal(1.23m, back.UsedUsd);
		Assert.True(back.IsCumulative);
		Assert.Equal(window, back);
	}

	[Fact]
	public void TC_AM_94_NullMembers_AreOmittedFromTheWire()
	{
		var json = JsonSerializer.Serialize(new UsageWindowDto(10, Resets, false, "Credits"), TdcpJsonOptions.Default);

		Assert.DoesNotContain("usedUsd", json);
		Assert.DoesNotContain("isCumulative", json);
	}

	[Fact]
	public void TC_AM_94_AnOlderDaemonsWindow_LacksBoth_AndDoesNotThrow()
	{
		const string older = "{\"utilization\":37,\"resetsAtUtc\":\"2026-12-03T00:00:00+00:00\",\"isStale\":false,\"label\":\"5h\",\"durationMinutes\":300}";

		var window = JsonSerializer.Deserialize<UsageWindowDto>(older, TdcpJsonOptions.Default)!;

		Assert.Equal(37, window.Utilization);
		Assert.Null(window.UsedUsd);
		Assert.Null(window.IsCumulative);
	}

	[Fact]
	public void TC_AM_94_AWholeUsageResult_WithTheNewMembers_RoundTrips()
	{
		var result = new UsageResult(UsageEnv.OpenRouter, "OR DeepSeek", UsageState.Ok,
			new UsageWindowDto(15, Resets, false, "Today", UsedUsd: 1.5m),
			new UsageWindowDto(40, Resets, false, "Month", UsedUsd: 4m),
			UsageEnv.Start, Engine: "api");

		var back = JsonSerializer.Deserialize<UsageResult>(JsonSerializer.Serialize(result, TdcpJsonOptions.Default), TdcpJsonOptions.Default)!;

		Assert.Equal(result, back);
	}
}

/// <summary>TC.AM.95: <c>usage.get</c> with a <c>modelId</c> (FR.34.33, decision A4).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class UsageGetModelIdTests : IDisposable
{
	private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "cm_test_usage_models_" + Path.GetRandomFileName());
	private readonly UsageEnv _env = new();
	private readonly StubUsageFetcher _fetcher = new();
	private readonly RemoteEventBus _bus = new();
	private readonly RemoteUsageService _sut;
	private readonly UsageRpcModule _module;
	private readonly List<RemoteNotification> _published = [];

	public UsageGetModelIdTests()
	{
		Directory.CreateDirectory(_tempDir);
		var settings       = new AppSettingsService(_tempDir);
		var profileService = new FakeProfileServiceForTurnService();
		_bus.Published += n =>
		{
			lock (_published)
				_published.Add(n);
		};

		_fetcher.Result = new UsageFetchResultModel(UsageState.Ok, new ClaudeUsageData(
			37, _env.Clock.GetUtcNow().AddHours(2), "normal", 12, _env.Clock.GetUtcNow().AddDays(3), "normal"));

		_sut = new RemoteUsageService(_fetcher, new StubDesktopUsage(), profileService, settings, new ProfileLabelService(profileService, settings), _bus,
			_env.Clock, fetchWait: TimeSpan.FromSeconds(5), engineSources: [_env.Service], apiModels: _env.Models);
		_module = new UsageRpcModule(_sut);

		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 200, UsageEnv.VeniceBody(40, 10));
		_env.Keys.Respond(UsageEnv.OpenRouterKeyUrlPart, 200, UsageEnv.OpenRouterKeyBody(10m, 1.5m, 4m));
	}

	public void Dispose()
	{
		_bus.Dispose();
		_env.Dispose();
		Directory.Delete(_tempDir, recursive: true);
	}

	[Fact]
	public async Task TC_AM_95_ATrackedModelId_AnswersTheApiEngine_WithTheDisplayName_AndTheProviderWindows()
	{
		var result = await _sut.GetAsync("default", CancellationToken.None, UsageEnv.Venice);

		Assert.Equal("api", result.Engine);
		Assert.Equal(UsageEnv.Venice, result.ProfileId);
		Assert.Equal("Venice 4", result.ProfileName);
		Assert.Equal(UsageState.Ok, result.State);
		Assert.Equal("USD", result.FiveHour!.Label);
		Assert.Equal("Credits", result.SevenDay!.Label);
		Assert.Equal(0, _fetcher.Calls);   // the Claude profile reader was not touched
	}

	[Fact]
	public async Task TC_AM_95_OpenRouter_AnswersDollarWindows()
	{
		var result = await _sut.GetAsync("default", CancellationToken.None, UsageEnv.OpenRouter);

		Assert.Equal("api", result.Engine);
		Assert.Equal("OR DeepSeek", result.ProfileName);
		Assert.Equal(1.5m, result.FiveHour!.UsedUsd);
		Assert.Equal(4m, result.SevenDay!.UsedUsd);
	}

	[Fact]
	public async Task TC_AM_95_AKnownButUntrackedModelId_AnswersTheOrdinaryProfileResult()
	{
		var result = await _sut.GetAsync("default", CancellationToken.None, UsageEnv.Untracked);

		Assert.Equal("default", result.ProfileId);
		Assert.Null(result.Engine);
		Assert.Equal(37, result.FiveHour!.Utilization);
		Assert.Equal(1, _fetcher.Calls);
		Assert.Empty(_env.Keys.Requests);   // no provider call for an untracked host
	}

	[Theory]
	[InlineData("api:nope")]
	[InlineData("gpt-5")]
	[InlineData("")]
	public async Task TC_AM_95_AnUnknownModelId_IsInvalidParams(string modelId)
	{
		await Assert.ThrowsAsync<TdcpInvalidParamsException>(() => _sut.GetAsync("default", CancellationToken.None, modelId));
		Assert.Equal(0, _fetcher.Calls);
	}

	[Fact]
	public async Task TC_AM_95_WithoutAModelId_TheClaudeProfileResultIsUnchanged()
	{
		var result = await _sut.GetAsync("default", CancellationToken.None);

		Assert.Equal("default", result.ProfileId);
		Assert.Null(result.Engine);
		Assert.Equal(37, result.FiveHour!.Utilization);
		Assert.Equal(12, result.SevenDay!.Utilization);
		Assert.Equal(1, _fetcher.Calls);
		Assert.Empty(_env.Keys.Requests);
	}

	[Fact]
	public async Task TC_AM_95_TheRpcMethod_ReadsAnOptionalModelId_AndSerializesTheWireShape()
	{
		var json = (await RemoteTestHelpers.CallAsync(_module, "usage.get", "{\"modelId\":\"api:venice-4\"}"))!;

		Assert.Equal("api", (string?)json["engine"]);
		Assert.Equal("api:venice-4", (string?)json["profileId"]);
		Assert.Equal("Venice 4", (string?)json["profileName"]);
		Assert.Equal("USD", (string?)json["fiveHour"]!["label"]);
		Assert.True((bool?)json["fiveHour"]!["isCumulative"]);
		Assert.Equal("Credits", (string?)json["sevenDay"]!["label"]);
		Assert.False(json["sevenDay"]!.AsObject().ContainsKey("isCumulative"));
	}

	[Fact]
	public async Task TC_AM_95_TheRpcMethod_WithoutAModelId_IsTheOrdinaryProfileCall_AndAWronglyTypedOneIsRejected()
	{
		var json = (await RemoteTestHelpers.CallAsync(_module, "usage.get", "{}"))!;
		Assert.Equal("default", (string?)json["profileId"]);
		Assert.False(json.AsObject().ContainsKey("engine"));

		await Assert.ThrowsAsync<TdcpInvalidParamsException>(() => RemoteTestHelpers.CallAsync(_module, "usage.get", "{\"modelId\":3}"));
		await Assert.ThrowsAsync<TdcpInvalidParamsException>(() => RemoteTestHelpers.CallAsync(_module, "usage.get", "{\"modelId\":\"api:nope\"}"));
	}

	[Fact]
	public async Task TC_AM_95_ANewProviderReading_PublishesUsageChanged_WithTheModelIdAsProfileId()
	{
		await _sut.GetAsync("default", CancellationToken.None, UsageEnv.Venice);

		Assert.True(await UsageEnv.Eventually(() =>
		{
			lock (_published)
				return _published.Any(n => n.Method == Constants.Remote.Events.UsageChanged && (string?)n.Params["profileId"] == UsageEnv.Venice);
		}));
	}
}
