using TessynDesktop.Models.Remote;

namespace TessynDesktop.Tests.ApiModels.UsageTracking;

/// <summary>TC.AM.89-TC.AM.91: the Venice baseline and the two windows (FR.34.29, FR.34.31). Numbers are invented.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class VeniceUsageTests : IDisposable
{
	private static readonly DateTimeOffset NextEpoch = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

	private readonly UsageEnv _env = new();

	public void Dispose() => _env.Dispose();

	private async Task<UsageResult> Read(double? bundle, double? usd, string? nextEpoch = "2026-12-03T00:00:00.000Z", bool afterTheFirst = true)
	{
		if (afterTheFirst && _env.Keys.Count(UsageEnv.VeniceUrlPart) > 0)
			_env.Stale();

		_env.Keys.Reset();
		_env.Keys.Respond(UsageEnv.VeniceUrlPart, 200, UsageEnv.VeniceBody(bundle, usd, nextEpoch));
		return await _env.Get();
	}

	// ---- TC.AM.89 ----

	[Fact]
	public async Task TC_AM_89_FirstGoodReading_IsTheBaseline_BothBarsAtRest()
	{
		var result = await Read(40, 10);

		Assert.Equal(UsageState.Ok, result.State);
		Assert.Equal(100, result.SevenDay!.Utilization);   // credits left
		Assert.Equal(0, result.FiveHour!.Utilization);     // USD used
	}

	[Fact]
	public async Task TC_AM_89_ASmallerBundle_LowersTheCreditsBar_AgainstTheUnchangedBaseline()
	{
		await Read(40, 10);

		var result = await Read(30, 10);

		Assert.Equal(75, result.SevenDay!.Utilization);
	}

	[Fact]
	public async Task TC_AM_89_ALargerBundle_RaisesTheBaseline_SoTheBarReadsFull_AndLaterSpendsAreMeasuredAgainstIt()
	{
		await Read(40, 10);
		var raised = await Read(50, 10);
		Assert.Equal(100, raised.SevenDay!.Utilization);

		var spent = await Read(25, 10);

		Assert.Equal(50, spent.SevenDay!.Utilization);   // 25 / 50, not 25 / 40
	}

	[Fact]
	public async Task TC_AM_89_TheBaselineNeverShrinks_AfterAnyNumberOfSmallerReadings()
	{
		await Read(40, 10);
		await Read(20, 10);
		await Read(10, 10);

		var result = await Read(20, 10);

		Assert.Equal(50, result.SevenDay!.Utilization);  // still 20 / 40
	}

	[Fact]
	public async Task TC_AM_89_TheBaselineIsPerModel_AndOnlyInMemory()
	{
		await Read(40, 10);

		using var other = new UsageEnv();
		other.Keys.Respond(UsageEnv.VeniceUrlPart, 200, UsageEnv.VeniceBody(8, 2));
		var result = await other.Get();

		Assert.Equal(100, result.SevenDay!.Utilization);  // a new service remembers nothing
	}

	// ---- TC.AM.90 ----

	[Fact]
	public async Task TC_AM_90_CreditsBar_IsLabelledCredits_ResetsAtNextEpochBegins_AndIsNotCumulative()
	{
		var result = await Read(40, 10);

		var credits = result.SevenDay!;
		Assert.Equal("Credits", credits.Label);
		Assert.Equal(NextEpoch, credits.ResetsAtUtc);
		Assert.False(credits.IsStale);
		Assert.NotEqual(true, credits.IsCumulative);
	}

	[Fact]
	public async Task TC_AM_90_UsdBar_IsLabelledUsd_AndCumulative()
	{
		await Read(40, 10);
		var result = await Read(40, 6);

		var usd = result.FiveHour!;
		Assert.Equal("USD", usd.Label);
		Assert.True(usd.IsCumulative);
		Assert.Equal(40, usd.Utilization, precision: 6);   // (10 - 6) / 10
		Assert.False(usd.IsStale);
		Assert.Null(usd.UsedUsd);
	}

	[Fact]
	public async Task TC_AM_90_TheAnswer_IsAnApiEngineReading_WithTheModelIdAndDisplayName()
	{
		var result = await Read(40, 10);

		Assert.Equal("api", result.Engine);
		Assert.Equal(UsageEnv.Venice, result.ProfileId);
		Assert.Equal("Venice 4", result.ProfileName);
		Assert.Equal(_env.Clock.GetUtcNow(), result.FetchedAtUtc);
	}

	[Fact]
	public async Task TC_AM_90_AZeroUsdBaseline_ReadsZeroPercentUsed()
	{
		var result = await Read(40, 0);

		Assert.Equal(0, result.FiveHour!.Utilization);
		Assert.True(result.FiveHour.IsCumulative);
	}

	[Fact]
	public async Task TC_AM_90_NoUsdInTheBalance_ShowsTheCreditsBar_AndOmitsTheDollarBar()
	{
		var result = await Read(40, null);

		Assert.Null(result.FiveHour);
		Assert.Equal(100, result.SevenDay!.Utilization);
		Assert.Equal("Credits", result.SevenDay.Label);
	}

	[Fact]
	public async Task TC_AM_90_NoBundleInTheBalance_ShowsTheDollarBar_AndAZeroFilledCreditsBar()
	{
		var result = await Read(null, 10);

		Assert.Equal("USD", result.FiveHour!.Label);
		Assert.Equal(0, result.FiveHour.Utilization);
		Assert.Equal("Credits", result.SevenDay!.Label);
		Assert.Equal(0, result.SevenDay.Utilization);
	}

	[Fact]
	public async Task TC_AM_90_TheCreditsBarIsStale_OnceNextEpochBeginsHasPassed()
	{
		await Read(40, 10, nextEpoch: "2026-12-02T11:00:00.000Z");   // the epoch ended an hour before "now"

		var result = await Read(40, 10, nextEpoch: "2026-12-02T11:00:00.000Z");

		Assert.True(result.SevenDay!.IsStale);
		Assert.False(result.FiveHour!.IsStale);
	}

	[Fact]
	public async Task TC_AM_90_AWindowUtilization_IsAlwaysClamped()
	{
		await Read(40, 10);

		// USD above the baseline (a top-up of dollars) can never read negative usage.
		var topped = await Read(40, 12);
		Assert.InRange(topped.FiveHour!.Utilization, 0, 100);
		Assert.InRange(topped.SevenDay!.Utilization, 0, 100);

		// A balance gone to zero reads exactly 100 % used and 0 % credits left.
		var empty = await Read(0, 0);
		Assert.Equal(0, empty.SevenDay!.Utilization);
		Assert.InRange(empty.FiveHour!.Utilization, 0, 100);
	}

	// ---- TC.AM.91 ----

	[Fact]
	public async Task TC_AM_91_ASpend_LowersTheBottomBar_AndRaisesTheTopBar_WithoutAResetSuffix()
	{
		var first = await Read(40, 10);
		Assert.Equal(0, first.FiveHour!.Utilization);
		Assert.Equal(100, first.SevenDay!.Utilization);

		var spent = await Read(30, 7.5);

		Assert.Equal(75, spent.SevenDay!.Utilization);
		Assert.Equal(25, spent.FiveHour!.Utilization);
		Assert.True(spent.FiveHour.IsCumulative);
	}

	[Fact]
	public async Task TC_AM_91_ATopUpWithALargerBundle_RaisesTheCreditsBaseline_AndDoesNotMoveTheDollarBar()
	{
		await Read(40, 10);
		var spent = await Read(30, 7.5);
		var dollarBarAfterSpend = spent.FiveHour!.Utilization;

		var toppedUp = await Read(60, 7.5);

		Assert.Equal(100, toppedUp.SevenDay!.Utilization);                 // recovered: baseline is now 60
		Assert.Equal(dollarBarAfterSpend, toppedUp.FiveHour!.Utilization); // the USD bar did not move
		Assert.Equal(25, toppedUp.FiveHour.Utilization);

		var spentAgain = await Read(45, 7.5);
		Assert.Equal(75, spentAgain.SevenDay!.Utilization);                // 45 / 60
	}

	[Fact]
	public async Task TC_AM_91_ASmallerBundle_DoesNotRaiseTheDollarSide()
	{
		await Read(40, 10);

		var result = await Read(35, 10);

		Assert.Equal(0, result.FiveHour!.Utilization);   // no spend of dollars: the dollar bar stays at rest
		Assert.Equal(87.5, result.SevenDay!.Utilization, precision: 6);
	}
}
