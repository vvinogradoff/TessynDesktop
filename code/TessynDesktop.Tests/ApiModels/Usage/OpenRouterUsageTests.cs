using TessynDesktop.Models.Remote;

namespace TessynDesktop.Tests.ApiModels.UsageTracking;

/// <summary>TC.AM.92-TC.AM.93: the OpenRouter today/month windows in dollars (FR.34.30). The clock stands at 2026-12-02 12:00 UTC.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class OpenRouterUsageTests : IDisposable
{
	private static readonly DateTimeOffset NextMidnight = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);
	private static readonly DateTimeOffset MonthEnd = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

	private readonly UsageEnv _env = new();

	public void Dispose() => _env.Dispose();

	private Task<UsageResult> Read(string keyBody, string? creditsBody = null)
	{
		_env.Keys.Respond(UsageEnv.OpenRouterKeyUrlPart, 200, keyBody);
		if (creditsBody != null)
			_env.Keys.Respond(UsageEnv.OpenRouterCreditsUrlPart, 200, creditsBody);
		return _env.Get(UsageEnv.OpenRouter);
	}

	// ---- TC.AM.92 ----

	[Fact]
	public async Task TC_AM_92_TodayAndMonth_AreDollarWindows_AgainstTheKeyLimit()
	{
		var result = await Read(UsageEnv.OpenRouterKeyBody(limit: 10m, daily: 1.5m, monthly: 4m));

		Assert.Equal(UsageState.Ok, result.State);
		Assert.Equal("api", result.Engine);
		Assert.Equal(UsageEnv.OpenRouter, result.ProfileId);
		Assert.Equal("OR DeepSeek", result.ProfileName);

		var today = result.FiveHour!;
		Assert.Equal("Today", today.Label);
		Assert.Equal(1.5m, today.UsedUsd);
		Assert.Equal(15, today.Utilization, precision: 6);
		Assert.Equal(NextMidnight, today.ResetsAtUtc);
		Assert.NotEqual(true, today.IsCumulative);

		var month = result.SevenDay!;
		Assert.Equal("Month", month.Label);
		Assert.Equal(4m, month.UsedUsd);
		Assert.Equal(40, month.Utilization, precision: 6);
		Assert.NotEqual(true, month.IsCumulative);
	}

	[Fact]
	public async Task TC_AM_92_TheMonthResets_AtTheEffectiveBudgetReset_WhenItIsMonthly()
	{
		var result = await Read(UsageEnv.OpenRouterKeyBody(10m, 1m, 2m, budgetInterval: "monthly", budgetResetsAt: "2026-12-15T00:00:00Z"));

		Assert.Equal(new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero), result.SevenDay!.ResetsAtUtc);
		Assert.Equal(NextMidnight, result.FiveHour!.ResetsAtUtc);   // today is always the UTC midnight
	}

	[Theory]
	[InlineData("daily")]
	[InlineData("weekly")]
	[InlineData(null)]
	public async Task TC_AM_92_TheMonthResets_AtTheEndOfTheUtcMonth_WhenTheBudgetIsNotMonthly(string? interval)
	{
		var result = await Read(UsageEnv.OpenRouterKeyBody(10m, 1m, 2m, budgetInterval: interval, budgetResetsAt: "2026-12-05T00:00:00Z"));

		Assert.Equal(MonthEnd, result.SevenDay!.ResetsAtUtc);
	}

	[Fact]
	public async Task TC_AM_92_AMissingLimit_UsesCreditsTotalCredits_AndAsksCreditsOnlyThen()
	{
		var result = await Read(
			UsageEnv.OpenRouterKeyBody(limit: null, daily: 1.5m, monthly: 4m),
			UsageEnv.OpenRouterCreditsBody(totalCredits: 20m));

		Assert.Equal(7.5, result.FiveHour!.Utilization, precision: 6);   // 1.5 / 20
		Assert.Equal(20, result.SevenDay!.Utilization, precision: 6);    // 4 / 20
		Assert.Equal(1, _env.Keys.Count(UsageEnv.OpenRouterCreditsUrlPart));
	}

	[Fact]
	public async Task TC_AM_92_AKeyLimit_MakesNoCreditsRequest()
	{
		await Read(UsageEnv.OpenRouterKeyBody(10m, 1m, 2m), UsageEnv.OpenRouterCreditsBody(500m));

		Assert.Equal(0, _env.Keys.Count(UsageEnv.OpenRouterCreditsUrlPart));
		Assert.Equal(1, _env.Keys.Count(UsageEnv.OpenRouterKeyUrlPart));
	}

	[Fact]
	public async Task TC_AM_92_ASubdomainHost_IsReadLikeTheMainOne()
	{
		var keys = new ScriptedKeyStore();
		keys.Respond(UsageEnv.OpenRouterKeyUrlPart, 200, UsageEnv.OpenRouterKeyBody(10m, 1m, 2m));
		var models = new FixedApiModels(UsageEnv.Model("api:opr-eu", "OR EU", "https://eu.openrouter.ai/api/v1/chat/completions", "or-eu"));
		using var service = new TessynDesktop.Services.ApiModels.ProviderUsageService(keys, models, _env.Registry, _env.Settings, _env.Clock);

		var result = await service.GetAsync("api:opr-eu", CancellationToken.None);

		Assert.Equal("Today", result.FiveHour!.Label);
		// The read goes to the provider's own host, with the model's key name.
		Assert.Contains(keys.Requests, r => r.Name == "or-eu" && r.Url == "https://openrouter.ai/api/v1/key");
	}

	[Fact]
	public async Task TC_AM_92_UsageAboveTheLimit_ClampsTheUtilization_ButShowsTheRealAmount()
	{
		var result = await Read(UsageEnv.OpenRouterKeyBody(limit: 2m, daily: 3m, monthly: 5m));

		Assert.Equal(100, result.FiveHour!.Utilization);
		Assert.Equal(3m, result.FiveHour.UsedUsd);
		Assert.Equal(100, result.SevenDay!.Utilization);
		Assert.Equal(5m, result.SevenDay.UsedUsd);
	}

	// ---- TC.AM.93 ----

	[Fact]
	public async Task TC_AM_93_NoLimitAndNoTotalCredits_ShowsTheAmounts_AtZeroPercent_NeverExhausted()
	{
		var result = await Read(
			UsageEnv.OpenRouterKeyBody(limit: null, daily: 1.5m, monthly: 4m),
			UsageEnv.OpenRouterCreditsBody(totalCredits: null));

		Assert.Equal(UsageState.Ok, result.State);
		Assert.Equal(1.5m, result.FiveHour!.UsedUsd);
		Assert.Equal(0, result.FiveHour.Utilization);
		Assert.NotEqual(true, result.FiveHour.IsExhausted);
		Assert.Equal(4m, result.SevenDay!.UsedUsd);
		Assert.Equal(0, result.SevenDay.Utilization);
		Assert.NotEqual(true, result.SevenDay.IsExhausted);
		Assert.Null(result.Exhausted);
	}

	[Fact]
	public async Task TC_AM_93_NoLimit_AndTheCreditsRequestFailing_StillShowsTheAmounts()
	{
		_env.Keys.Respond(UsageEnv.OpenRouterCreditsUrlPart, 500, null);

		var result = await Read(UsageEnv.OpenRouterKeyBody(limit: null, daily: 0.25m, monthly: 0.75m));

		Assert.Equal(UsageState.Ok, result.State);
		Assert.Equal(0.25m, result.FiveHour!.UsedUsd);
		Assert.Equal(0, result.FiveHour.Utilization);
	}

	[Fact]
	public async Task TC_AM_93_AbsentUsageMembers_ReadAsZeroDollars()
	{
		_env.Keys.Respond(UsageEnv.OpenRouterKeyUrlPart, 200, "{\"data\":{\"limit\":10}}");

		var result = await _env.Get(UsageEnv.OpenRouter);

		Assert.Equal(0m, result.FiveHour!.UsedUsd);
		Assert.Equal(0m, result.SevenDay!.UsedUsd);
		Assert.Equal(0, result.FiveHour.Utilization);
	}
}
