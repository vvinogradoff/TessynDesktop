using System.Globalization;
using System.Text.Json;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services;

namespace TessynDesktop.Tests.ApiModels.UsageTracking;

/// <summary>The remaining-balance line <c>UsageResult.usageText</c>, formatted by the daemon (FR.34.31, FR.34.33, decision A6).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class UsageTextTests : IDisposable
{
	private readonly UsageEnv _env = new();

	public void Dispose() => _env.Dispose();

	private async Task<UsageResult> Venice(double? bundle, double? usd)
	{
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 200, UsageEnv.VeniceBody(bundle, usd));
		return await _env.Get();
	}

	private async Task<UsageResult> OpenRouter(string keyBody, string? creditsBody = null)
	{
		_env.Keys.Respond(UsageEnv.OpenRouterKeyUrlPart, 200, keyBody);
		if (creditsBody != null)
			_env.Keys.Respond(UsageEnv.OpenRouterCreditsUrlPart, 200, creditsBody);
		return await _env.Get(UsageEnv.OpenRouter);
	}

	[Fact]
	public async Task UsageText_Venice_ShowsCreditsAndUsdLeft()
	{
		var result = await Venice(12.5, 3);

		Assert.Equal("Credits left 12.5 · USD left $3.00", result.UsageText);
	}

	[Fact]
	public async Task UsageText_Venice_WithoutUsd_ShowsCreditsOnly()
	{
		var result = await Venice(12.5, null);

		Assert.Equal("Credits left 12.5", result.UsageText);
	}

	[Fact]
	public async Task UsageText_Venice_WithoutBundle_ShowsUsdOnly()
	{
		var result = await Venice(null, 3);

		Assert.Equal("USD left $3.00", result.UsageText);
	}

	[Fact]
	public async Task UsageText_Venice_WithNeitherBalance_IsNull()
	{
		var result = await Venice(null, null);

		Assert.Equal(UsageState.Ok, result.State);
		Assert.Null(result.UsageText);
	}

	[Fact]
	public async Task UsageText_Venice_FollowsTheLatestBalance_NotTheBaseline()
	{
		await Venice(40, 10);
		_env.Stale();
		_env.Keys.Reset();

		var result = await Venice(30, 7.5);

		Assert.Equal("Credits left 30 · USD left $7.50", result.UsageText);
	}

	[Fact]
	public async Task UsageText_OpenRouter_WithAKeyLimit_ShowsTheLimitLeft()
	{
		// usage 6.5 against a limit of 10 (the key body's all-time "usage").
		var result = await OpenRouter(UsageEnv.OpenRouterKeyBody(limit: 10m, daily: 1m, monthly: 2m));

		Assert.Equal("Limit left $3.50", result.UsageText);
	}

	[Fact]
	public async Task UsageText_OpenRouter_LimitFromCredits_ShowsTheCreditsLeft()
	{
		var result = await OpenRouter(
			UsageEnv.OpenRouterKeyBody(limit: null, daily: 1m, monthly: 2m),
			UsageEnv.OpenRouterCreditsBody(totalCredits: 20m, totalUsage: 6.5m));

		Assert.Equal("Limit left $13.50", result.UsageText);
	}

	[Fact]
	public async Task UsageText_OpenRouter_WithNoLimit_AsksToConfirmIt()
	{
		var result = await OpenRouter(
			UsageEnv.OpenRouterKeyBody(limit: null, daily: 1m, monthly: 2m),
			UsageEnv.OpenRouterCreditsBody(totalCredits: null));

		Assert.Equal("Confirm your limit on OpenRouter", result.UsageText);
	}

	[Fact]
	public async Task UsageText_IsTheSameInEveryCulture_BecauseItIsAWireText()
	{
		var previous = CultureInfo.CurrentCulture;
		try
		{
			CultureInfo.CurrentCulture = new CultureInfo("de-DE");
			var venice = await Venice(12.5, 3.25);
			var openRouter = await OpenRouter(UsageEnv.OpenRouterKeyBody(limit: 10m, daily: 1m, monthly: 2m));

			Assert.Equal("Credits left 12.5 · USD left $3.25", venice.UsageText);
			Assert.Equal("Limit left $3.50", openRouter.UsageText);
		}
		finally
		{
			CultureInfo.CurrentCulture = previous;
		}
	}

	[Fact]
	public async Task UsageText_IsAbsent_WithoutAReading()
	{
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 500, null);

		var result = await _env.Get();

		Assert.Null(result.FiveHour);
		Assert.Null(result.UsageText);
	}

	[Fact]
	public async Task UsageText_IsKeptWithTheFrozenReading_AfterA401()
	{
		var first = await Venice(12.5, 3);
		_env.Keys.Reset();
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 401, null);
		_env.Stale();
		await _env.Get();
		_env.Stale();

		var frozen = await _env.Get();

		Assert.Equal(first.UsageText, frozen.UsageText);
		Assert.Equal("Credits left 12.5 · USD left $3.00", frozen.UsageText);
	}

	[Fact]
	public async Task UsageText_IsAbsent_WhenA401HasNoEarlierReading()
	{
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 401, null);

		var result = await _env.Get();

		Assert.Equal(UsageState.Unauthorized, result.State);
		Assert.Null(result.UsageText);
	}

	[Fact]
	public void UsageText_RoundTripsOnTheWire_AndIsOmittedWhenNull()
	{
		var result = new UsageResult(UsageEnv.Venice, "Venice 4", UsageState.Ok, null, null, UsageEnv.Start, Engine: "api",
			UsageText: "Credits left 12.5 · USD left $3.00");

		var json = JsonSerializer.Serialize(result, TdcpJsonOptions.Default);
		var back = JsonSerializer.Deserialize<UsageResult>(json, TdcpJsonOptions.Default)!;

		Assert.Contains("\"usageText\":", json);
		Assert.Equal(result, back);

		var without = JsonSerializer.Serialize(result with { UsageText = null }, TdcpJsonOptions.Default);
		Assert.DoesNotContain("usageText", without);
	}

	[Fact]
	public void UsageText_AnOlderDaemonsResult_LacksIt_AndDoesNotThrow()
	{
		const string older = "{\"profileId\":\"default\",\"profileName\":\"Me\",\"state\":\"ok\",\"fetchedAtUtc\":\"2026-12-02T12:00:00+00:00\"}";

		var result = JsonSerializer.Deserialize<UsageResult>(older, TdcpJsonOptions.Default)!;

		Assert.Null(result.UsageText);
	}
}

/// <summary>A Claude profile result and an untracked model's result never carry <c>usageText</c> (FR.34.31).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class UsageTextAbsenceTests : IDisposable
{
	private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "cm_test_usage_text_" + Path.GetRandomFileName());
	private readonly UsageEnv _env = new();
	private readonly RemoteEventBus _bus = new();
	private readonly RemoteUsageService _sut;

	public UsageTextAbsenceTests()
	{
		Directory.CreateDirectory(_tempDir);
		var settings       = new AppSettingsService(_tempDir);
		var profileService = new FakeProfileServiceForTurnService();
		var fetcher = new StubUsageFetcher
		{
			Result = new UsageFetchResultModel(UsageState.Ok, new ClaudeUsageData(
				37, _env.Clock.GetUtcNow().AddHours(2), "normal", 12, _env.Clock.GetUtcNow().AddDays(3), "normal")),
		};
		_sut = new RemoteUsageService(fetcher, new StubDesktopUsage(), profileService, settings, new ProfileLabelService(profileService, settings), _bus,
			_env.Clock, fetchWait: TimeSpan.FromSeconds(5), engineSources: [_env.Service], apiModels: _env.Models);
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 200, UsageEnv.VeniceBody(40, 10));
	}

	public void Dispose()
	{
		_bus.Dispose();
		_env.Dispose();
		Directory.Delete(_tempDir, recursive: true);
	}

	[Fact]
	public async Task AClaudeProfileResult_HasNoUsageText_OnTheObjectOrTheWire()
	{
		var result = await _sut.GetAsync("default", CancellationToken.None);

		Assert.Null(result.UsageText);
		Assert.DoesNotContain("usageText", JsonSerializer.Serialize(result, TdcpJsonOptions.Default));
	}

	[Fact]
	public async Task AnUntrackedModelsResult_HasNoUsageText()
	{
		var result = await _sut.GetAsync("default", CancellationToken.None, UsageEnv.Untracked);

		Assert.Null(result.UsageText);
	}

	[Fact]
	public async Task ATrackedModelsResult_ThroughUsageGet_CarriesTheLine()
	{
		var result = await _sut.GetAsync("default", CancellationToken.None, UsageEnv.Venice);

		Assert.Equal("Credits left 40 · USD left $10.00", result.UsageText);
		Assert.Contains("\"usageText\":\"Credits left 40", JsonSerializer.Serialize(result, TdcpJsonOptions.Default));
	}
}
