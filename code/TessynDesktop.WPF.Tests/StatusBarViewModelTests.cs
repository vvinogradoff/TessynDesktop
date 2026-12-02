using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.Client;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.Rendering;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.State;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Tests;

/// <summary>The status bar's model line and usage meters (W10a, FR.18).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class StatusBarViewModelTests : IDisposable
{
	private static readonly DateTimeOffset Reset = new(2026, 11, 16, 14, 5, 0, TimeSpan.Zero);

	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-statusbar-" + Guid.NewGuid().ToString("N"));
	private readonly FakeTessynClient _client = new();
	private readonly TreeBuilder _b = new();

	public void Dispose() => TestDirectory.Delete(_root);

	private static UsageResult Ok(string profile, double five, double seven, bool stale = false) =>
		new(profile, profile, UsageState.Ok, new UsageWindowDto(five, Reset, stale), new UsageWindowDto(seven, Reset.AddDays(2), stale), Reset);

	private async Task<(MainViewModel Main, StatusBarViewModel Bar)> StartAsync()
	{
		_client.Directories = [_b.Directory("d1", "Repo", [], _b.Session("s1", "Top"))];
		_client.Sessions["s1"] = FakeSession.WithEntries(3, "Session s1");
		_client.Catalog = new CatalogResult(
			[new ModelOptionDto("default", "Default", null), new ModelOptionDto("claude-opus-5-5", "Opus 5.5", ModelProvider.Anthropic), new ModelOptionDto("qwen3", "Qwen 3", ModelProvider.Ollama),
				new ModelOptionDto("api:deepseek-v4-flash", "DeepSeek V4 Flash", ModelProvider.Api)],
			["default"], [new ProfileOptionDto("default", "Default"), new ProfileOptionDto("p2", "Work")]);

		var store = new JsonClientStateStore(new AppPaths(_root), NullLogger<JsonClientStateStore>.Instance, TimeSpan.FromMilliseconds(10));
		await store.LoadAsync();
		var ui = new ImmediateUiDispatcher();
		var locator = new ScriptedLocator();
		locator.Results.Enqueue(new DaemonDiscoveryResult(DaemonDiscoveryStatus.Found, new DaemonEndpoint(new Uri("http://127.0.0.1:1/tdcp"), "t", "r", 1)));
		var connection = new ConnectionViewModel(locator, new FixedClientFactory(_client), ui, NullLogger<ConnectionViewModel>.Instance, TimeSpan.FromMilliseconds(5));
		var main = new MainViewModel(
			connection,
			c => new TreeViewModel(c, ui, NullLogger<TreeViewModel>.Instance, TimeSpan.Zero),
			c => new SessionPaneViewModel(c, new FakeTranscriptSurface(), new MarkdigEntryRenderer(new UrlPolicy()), new FakeUrlLauncher(), ui,
				new SwitchLatencyTracker(NullLogger<SwitchLatencyTracker>.Instance), NullLogger<SessionPaneViewModel>.Instance),
			store,
			NullLogger<MainViewModel>.Instance);

		var bar = new StatusBarViewModel(connection, main, ui, NullLogger<StatusBarViewModel>.Instance);
		await main.StartAsync(CancellationToken.None);
		await main.Tree!.WhenIdleAsync();
		await main.Session!.InitializeAsync();
		return (main, bar);
	}

	[Fact]
	public async Task OnConnect_ReadsTheDefaultProfilesUsage_AndShowsBothMeters()
	{
		_client.Usage["default"] = Ok("default", 37, 12);

		var (_, bar) = await StartAsync();

		Assert.Contains("default", _client.UsageRequests);
		Assert.True(bar.HasUsage);
		Assert.Equal(37, bar.FiveHourPercent);
		Assert.Equal(12, bar.SevenDayPercent);
		Assert.StartsWith("5h: 37%  resets ", bar.FiveHourLabel);
		Assert.StartsWith("7d: 12%  resets ", bar.SevenDayLabel);
		Assert.Equal(string.Empty, bar.UsageNote);
	}

	[Fact]
	public async Task StaleReading_ShowsThePercentageOnly()
	{
		_client.Usage["default"] = Ok("default", 80, 55, stale: true);

		var (_, bar) = await StartAsync();

		Assert.Equal("5h: 80%", bar.FiveHourLabel);
		Assert.Equal("7d: 55%", bar.SevenDayLabel);
	}

	[Fact]
	public async Task UsageChanged_ForTheShownProfile_RefreshesTheMeters()
	{
		_client.Usage["default"] = Ok("default", 10, 5);
		var (_, bar) = await StartAsync();

		_client.Usage["default"] = Ok("default", 64, 21);
		_client.RaiseNotification(RemoteProtocol.Events.UsageChanged, new UsageChangedPayload("default"));

		Assert.Equal(64, bar.FiveHourPercent);
		Assert.Equal(21, bar.SevenDayPercent);
	}

	[Fact]
	public async Task UsageChanged_ForAnotherProfile_AsksNothing()
	{
		_client.Usage["default"] = Ok("default", 10, 5);
		var (_, bar) = await StartAsync();
		var before = _client.UsageRequests.Count;

		_client.RaiseNotification(RemoteProtocol.Events.UsageChanged, new UsageChangedPayload("p2"));

		Assert.Equal(before, _client.UsageRequests.Count);
		Assert.Equal(10, bar.FiveHourPercent);
	}

	[Fact]
	public async Task Resync_ReadsTheUsageAgain()
	{
		_client.Usage["default"] = Ok("default", 10, 5);
		var (_, bar) = await StartAsync();

		_client.Usage["default"] = Ok("default", 90, 40);
		_client.RaiseResync();

		Assert.Equal(90, bar.FiveHourPercent);
	}

	[Fact]
	public async Task OpeningASessionOfAnotherProfile_SwitchesTheMetersToThatProfile()
	{
		_client.Usage["default"] = Ok("default", 10, 5);
		_client.Usage["p2"] = Ok("p2", 71, 33);
		var (main, bar) = await StartAsync();

		await main.Session!.OpenAsync("s1", "Top");
		main.Session.SelectedProfile = main.Session.Profiles.Single(p => p.Id == "p2");

		Assert.Equal("p2", bar.ProfileId);
		Assert.Equal(71, bar.FiveHourPercent);
		Assert.Equal(33, bar.SevenDayPercent);
	}

	[Theory]
	[InlineData(UsageState.Unauthorized, "Usage: sign in again")]
	[InlineData(UsageState.Unavailable, "Usage unavailable")]
	public async Task WithoutAReading_TheMetersHide_AndANoteSaysWhy(UsageState state, string note)
	{
		_client.Usage["default"] = new UsageResult("default", "default", state, null, null, null);

		var (_, bar) = await StartAsync();

		Assert.False(bar.HasUsage);
		Assert.Equal(note, bar.UsageNote);
		Assert.True(bar.HasNote);
	}

	[Fact]
	public async Task Pending_HidesTheMeters_WithoutANote()
	{
		var (_, bar) = await StartAsync();

		Assert.False(bar.HasUsage);
		Assert.False(bar.HasNote);
	}

	[Fact]
	public async Task ModelLine_FollowsTheSelectedModel_AndIsEmptyWithoutASession()
	{
		var (main, bar) = await StartAsync();
		Assert.Equal(string.Empty, bar.ModelText);

		await main.Session!.OpenAsync("s1", "Top");
		main.Session.SelectedModel = main.Session.Models.Single(m => m.Id == "claude-opus-5-5");
		Assert.Equal("claude-opus-5-5", bar.ModelText);

		main.Session.SelectedModel = main.Session.Models.Single(m => m.Id == "qwen3");
		Assert.Equal("qwen3  ·  local", bar.ModelText);

		main.Session.SelectedModel = main.Session.Models.Single(m => m.Id == "default");
		Assert.Equal(string.Empty, bar.ModelText);
	}

	/// <summary>TC.AM.31: the model line has no price part for any model; an API model shows its display name and "API", Ollama still "local".</summary>
	[Fact]
	public void TC_AM_31_ModelText_HasNoPrice_AnApiModelShowsItsDisplayNameAndApi()
	{
		Assert.Equal("claude-opus-5-5", StatusBarText.Model("claude-opus-5-5", ModelProvider.Anthropic));
		Assert.Equal("qwen3  ·  local", StatusBarText.Model("qwen3", ModelProvider.Ollama));
		Assert.Equal("DeepSeek V4 Flash  ·  API", StatusBarText.Model("api:deepseek-v4-flash", ModelProvider.Api, "DeepSeek V4 Flash"));
		Assert.Equal("api:x  ·  API", StatusBarText.Model("api:x", ModelProvider.Api));
		Assert.Equal(string.Empty, StatusBarText.Model(null, null));
	}

	private static UsageResult Provider(string modelId, UsageWindowDto top, UsageWindowDto bottom, string? usageText = null) =>
		new(modelId, "DeepSeek V4 Flash", UsageState.Ok, top, bottom, Reset, "api", UsageText: usageText);

	/// <summary>TC.AM.98: an API model reads the provider windows (with the model id); a Claude model returns to the profile bars; usage.changed with the model id refreshes.</summary>
	[Fact]
	public async Task TC_AM_98_ApiModel_ReadsProviderUsage_AndSwitchingBackRestoresTheProfileBars()
	{
		_client.Usage["default"] = Ok("default", 37, 12);
		_client.Usage["api:deepseek-v4-flash"] = Provider("api:deepseek-v4-flash",
			new UsageWindowDto(41, Reset, false, "USD", IsCumulative: true), new UsageWindowDto(73, Reset, false, "Credits", 1440), "Balance: $12.34 left");
		var (main, bar) = await StartAsync();
		Assert.False(bar.HasUsageText);

		await main.Session!.OpenAsync("s1", "Top");
		main.Session.SelectedModel = main.Session.Models.Single(m => m.Id == "api:deepseek-v4-flash");

		Assert.Equal("api:deepseek-v4-flash", _client.UsageModelRequests[^1]);
		Assert.Equal("Balance: $12.34 left", bar.UsageText);
		Assert.True(bar.HasUsageText);
		Assert.Equal("USD: 41%", bar.FiveHourLabel);
		Assert.StartsWith("Credits: 73%  resets ", bar.SevenDayLabel);

		_client.Usage["api:deepseek-v4-flash"] = Provider("api:deepseek-v4-flash",
			new UsageWindowDto(50, Reset, false, "USD", IsCumulative: true), new UsageWindowDto(60, Reset, false, "Credits", 1440));
		_client.RaiseNotification(RemoteProtocol.Events.UsageChanged, new UsageChangedPayload("api:deepseek-v4-flash"));
		Assert.Equal("USD: 50%", bar.FiveHourLabel);

		main.Session.SelectedModel = main.Session.Models.Single(m => m.Id == "claude-opus-5-5");
		Assert.Null(_client.UsageModelRequests[^1]);
		Assert.Equal(37, bar.FiveHourPercent);
		Assert.StartsWith("5h: 37%  resets ", bar.FiveHourLabel);
		Assert.Equal(string.Empty, bar.UsageText);
		Assert.False(bar.HasUsageText);
	}

	/// <summary>TC.AM.98: a provider result without a balance line shows none, and an unavailable reading clears a previous line.</summary>
	[Fact]
	public async Task TC_AM_98_UsageText_IsAbsentWithoutOne_AndClearedWhenTheReadingFails()
	{
		_client.Usage["api:deepseek-v4-flash"] = Provider("api:deepseek-v4-flash",
			new UsageWindowDto(41, Reset, false, "USD", IsCumulative: true), new UsageWindowDto(73, Reset, false, "Credits", 1440));
		var (main, bar) = await StartAsync();

		await main.Session!.OpenAsync("s1", "Top");
		main.Session.SelectedModel = main.Session.Models.Single(m => m.Id == "api:deepseek-v4-flash");
		Assert.True(bar.HasUsage);
		Assert.False(bar.HasUsageText);

		_client.Usage["api:deepseek-v4-flash"] = Provider("api:deepseek-v4-flash",
			new UsageWindowDto(41, Reset, false, "USD", IsCumulative: true), new UsageWindowDto(73, Reset, false, "Credits", 1440), "Balance: $1.00 left");
		_client.RaiseNotification(RemoteProtocol.Events.UsageChanged, new UsageChangedPayload("api:deepseek-v4-flash"));
		Assert.Equal("Balance: $1.00 left", bar.UsageText);

		_client.Usage["api:deepseek-v4-flash"] = new UsageResult("api:deepseek-v4-flash", "x", UsageState.Unavailable, null, null, null);
		_client.RaiseNotification(RemoteProtocol.Events.UsageChanged, new UsageChangedPayload("api:deepseek-v4-flash"));
		Assert.False(bar.HasUsageText);
	}

	/// <summary>TC.AM.99: a window with UsedUsd shows the amount, a null UsedUsd the plain percentage.</summary>
	[Fact]
	public async Task TC_AM_99_UsedUsd_ShowsTheDollarAmount_NullShowsThePercentage()
	{
		_client.Usage["default"] = Ok("default", 37, 12);
		_client.Usage["api:deepseek-v4-flash"] = Provider("api:deepseek-v4-flash",
			new UsageWindowDto(12, Reset, false, "Today", 1440, UsedUsd: 1.23m), new UsageWindowDto(21, Reset, false, "Month", 43200, UsedUsd: 2.1m));
		var (main, bar) = await StartAsync();

		await main.Session!.OpenAsync("s1", "Top");
		main.Session.SelectedModel = main.Session.Models.Single(m => m.Id == "api:deepseek-v4-flash");

		Assert.StartsWith("Today: $1.23 (used)  resets ", bar.FiveHourLabel);
		Assert.StartsWith("Month: $2.10 (used)  resets ", bar.SevenDayLabel);

		Assert.Equal("Today: 12%", StatusBarText.Window(new UsageWindowDto(12, Reset, true, "Today", 1440), "5h", 300));
		Assert.DoesNotContain("$", StatusBarText.Window(new UsageWindowDto(12, Reset, false, "Today", 1440, UsedUsd: null), "5h", 300));
	}

	/// <summary>TC.AM.31: an API session shows the model line, and the plan bars exactly as for any session (no hiding rule, FR.34.18).</summary>
	[Fact]
	public async Task TC_AM_31_AnApiSession_ShowsTheApiLine_AndTheSameUsageBars()
	{
		_client.Usage["default"] = Ok("default", 37, 12);
		// A4: the daemon answers an untracked API host with the ordinary profile result.
		_client.Usage["api:deepseek-v4-flash"] = Ok("default", 37, 12);
		var (main, bar) = await StartAsync();

		await main.Session!.OpenAsync("s1", "Top");
		main.Session.SelectedModel = main.Session.Models.Single(m => m.Id == "api:deepseek-v4-flash");

		Assert.Equal("DeepSeek V4 Flash  ·  API", bar.ModelText);
		Assert.True(bar.HasUsage);
		Assert.Equal(37, bar.FiveHourPercent);
		Assert.Equal(12, bar.SevenDayPercent);
	}
}
