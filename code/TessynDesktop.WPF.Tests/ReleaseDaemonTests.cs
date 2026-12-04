using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.Client;
using TessynDesktop.Models.Remote;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.Switch;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Tests;

/// <summary>FR.35 / TC.REL: versions, the stale-daemon banner by version, and refreshing the host folder from a staged release.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ReleaseDaemonTests : IDisposable
{
	private sealed class ManualTime : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(2026, 12, 2, 8, 0, 0, TimeSpan.Zero);
	}

	private sealed class FakeStarter : IHostProcessStarter
	{
		public int Starts { get; private set; }

		public IHostProcess? Start(string executable, IReadOnlyList<string> arguments, string workingDirectory, HostStartMode mode)
		{
			Starts++;
			return new LiveProcess();
		}
	}

	private sealed class LiveProcess : IHostProcess
	{
		public bool HasExited => false;

		public void Dispose()
		{
		}
	}

	private sealed class FreeGuard : IHostPresence
	{
		public bool IsHostRunning() => false;
	}

	private sealed class FakeProbe : IDaemonBuildProbe
	{
		public RunningDaemonBuild? Inspect(int pid) => null;
	}

	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-release-daemon-" + Guid.NewGuid().ToString("N"));

	public void Dispose() => TestDirectory.Delete(_root);

	private string RunFolder => Path.Combine(_root, "[Publish-WPF]");

	private string Updates => Path.Combine(_root, "updates");

	private PendingReleaseStore Store => new(Updates, NullLogger.Instance);

	// ---- versions ----

	[Theory]
	[InlineData("1.2.0.7", "1.2.0.7")]
	[InlineData("v1.2.0.7", "1.2.0.7")]
	[InlineData("1.2.0.7+abc1234", "1.2.0.7")]
	[InlineData("1.2.0", "1.2.0.0")]
	[InlineData("1.0.0+deadbeef", "1.0.0.0")]
	public void TC_REL_13_VersionsAreParsed_WithoutTheTagPrefixOrTheCommit(string text, string expected) =>
		Assert.Equal(new Version(expected), AppVersion.Parse(text));

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("latest")]
	[InlineData("v")]
	public void TC_REL_13_NoVersion_IsNull(string? text) => Assert.Null(AppVersion.Parse(text));

	[Theory]
	[InlineData("1.2.0.5+abc1234", "1.2.0.7", true)]
	[InlineData("1.2.0.5", "1.2.0.7", true)]
	[InlineData("1.1.9.99", "1.2.0.7", true)]
	[InlineData("1.0.0+abc", "1.2.0.7", true)]      // an old three-part version is older
	[InlineData("1.2.0.7+abc1234", "1.2.0.7", false)]
	[InlineData("1.2.0.8", "1.2.0.7", false)]
	[InlineData("t", "1.2.0.7", false)]             // unknown: no banner
	[InlineData(null, "1.2.0.7", false)]
	public void TC_REL_22_TheDaemonIsOlder_OnlyWhenItsKnownVersionIsBelowTheClients(string? daemon, string client, bool expected) =>
		Assert.Equal(expected, AppVersion.IsOlder(daemon, new Version(client)));

	[Fact]
	public void TC_REL_02_TheTitleBarShowsTheVersion_ForAReleaseBuild_OtherwiseTheBuildStamp()
	{
		// This test assembly is built as 1.2.0.<BuildNumber>; locally that is .0, which keeps the write-time stamp (FR.35).
		var version = AppVersion.Read(typeof(ReleaseDaemonTests).Assembly);
		var shown = BuildNumber.Read(typeof(ReleaseDaemonTests).Assembly);

		if (version is { Revision: > 0 })
			Assert.Equal("v" + version, shown);
		else
			Assert.Matches(@"^\d{6}\.\d{2}\.\d{4}$", shown);
	}

	// ---- the stale-daemon banner by version ----

	private async Task<ConnectionViewModel> ConnectAsync(string daemonVersion, Version? releaseClient)
	{
		var client = new FakeTessynClient { ServerInfo = new HelloResult(1, daemonVersion, "m", "r1", DateTimeOffset.UtcNow, [], 1, 0) };
		var locator = new ScriptedLocator();
		locator.Results.Enqueue(new DaemonDiscoveryResult(DaemonDiscoveryStatus.Found, new DaemonEndpoint(new Uri("http://127.0.0.1:1/tdcp"), "token", "run", 4321)));
		var restarter = new DaemonRestarter(null, new FakeProbe(), null!, null!, null!, null!, TimeSpan.FromSeconds(1), NullLogger.Instance);
		var connection = new ConnectionViewModel(locator, new FixedClientFactory(client), new ImmediateUiDispatcher(), NullLogger<ConnectionViewModel>.Instance,
			TimeSpan.FromMilliseconds(5), null, restarter, releaseClientVersion: releaseClient);
		await connection.RunAsync(CancellationToken.None);
		return connection;
	}

	private static async Task<bool> BecomesTrueAsync(Func<bool> condition)
	{
		var deadline = DateTime.UtcNow.AddSeconds(5);
		while (!condition() && DateTime.UtcNow < deadline)
			await Task.Delay(20);

		return condition();
	}

	[Fact]
	public async Task TC_REL_22_OnAReleaseInstall_AnOlderDaemonShowsTheStaleBanner()
	{
		var connection = await ConnectAsync("1.2.0.5+abc1234", new Version(1, 2, 0, 7));

		Assert.True(await BecomesTrueAsync(() => connection.IsDaemonOlder));
	}

	[Fact]
	public async Task TC_REL_22_ADaemonOfTheSameVersion_ShowsNoBanner()
	{
		var connection = await ConnectAsync("1.2.0.7+abc1234", new Version(1, 2, 0, 7));

		Assert.False(await BecomesTrueAsync(() => connection.IsDaemonOlder));
	}

	[Fact]
	public async Task TC_REL_22_NotOnAReleaseInstall_TheVersionIsNotLookedAt()
	{
		var connection = await ConnectAsync("1.0.0", releaseClient: null);

		Assert.False(await BecomesTrueAsync(() => connection.IsDaemonOlder));
	}

	// ---- the host folder, refreshed from a staged release ----

	private DaemonHostLauncher Launcher(string? source, FakeStarter starter) =>
		new(RunFolder, source, starter, new FreeGuard(), new ManualTime(), TimeSpan.FromSeconds(60), NullLogger.Instance, releaseStore: Store);

	/// <summary>A staged release whose client is installed but whose host folder was left out, and an old host in the run folder.</summary>
	private PendingRelease StageHostPending(PendingReleaseState state = PendingReleaseState.HostPending)
	{
		var staging = Path.Combine(Updates, "1.2.0.7", "staging");
		Directory.CreateDirectory(Path.Combine(staging, "host"));
		File.WriteAllText(Path.Combine(staging, "host", "TessynDesktop.exe"), "new host");
		File.WriteAllText(Path.Combine(staging, "host", "TessynDesktop.dll"), "new dll");
		Directory.CreateDirectory(Path.Combine(RunFolder, "host"));
		File.WriteAllText(Path.Combine(RunFolder, "host", "TessynDesktop.exe"), "old host");
		// ISSUE.017: BuildCopier treats a file of the same size and write time as identical, and "old host" and "new host" are both 8 bytes written
		// moments apart, so the copy was sometimes skipped as "current". An old host that is clearly older is never mistaken for the staged one.
		File.SetLastWriteTimeUtc(Path.Combine(RunFolder, "host", "TessynDesktop.exe"), DateTime.UtcNow.AddHours(-1));
		var marker = new PendingRelease("1.2.0.7", staging, state);
		Store.Write(marker);
		WaitUntilUnlocked(Store.MarkerPath);
		return marker;
	}

	/// <summary>
	/// ISSUE.017: PendingReleaseStore.Read deletes the marker when reading it fails with an IOException, so a scanner or indexer holding the file for a
	/// moment after the write makes the launcher see no marker. Wait (bounded) until the file opens exclusively before the launcher runs.
	/// </summary>
	private static void WaitUntilUnlocked(string path)
	{
		for (var attempt = 0; attempt < 100; attempt++)
		{
			try
			{
				using var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
				return;
			}
			catch (IOException)
			{
				Thread.Sleep(20);
			}
		}
	}

	[Fact]
	public async Task TC_REL_21_BeforeTheNextHostStart_TheHostFolderIsRefreshedFromTheStagedRelease_AndTheStagingIsDeleted()
	{
		StageHostPending();
		var starter = new FakeStarter();

		var outcome = await Launcher(source: null, starter).EnsureStartedAsync(DaemonDiscoveryStatus.NoDaemonFile, CancellationToken.None);

		Assert.Equal(HostLaunchOutcome.Started, outcome);
		Assert.Equal("new host", File.ReadAllText(Path.Combine(RunFolder, "host", "TessynDesktop.exe")));
		Assert.Equal("new dll", File.ReadAllText(Path.Combine(RunFolder, "host", "TessynDesktop.dll")));
		Assert.Null(Store.Read());
		Assert.False(Directory.Exists(Path.Combine(Updates, "1.2.0.7")));
		Assert.Equal(1, starter.Starts);
	}

	[Fact]
	public async Task TC_REL_21_ARelease_NotYetInstalledByTheClient_LeavesTheHostFolderAlone()
	{
		StageHostPending(PendingReleaseState.Staged);

		await Launcher(source: null, new FakeStarter()).EnsureStartedAsync(DaemonDiscoveryStatus.NoDaemonFile, CancellationToken.None);

		Assert.Equal("old host", File.ReadAllText(Path.Combine(RunFolder, "host", "TessynDesktop.exe")));
		Assert.NotNull(Store.Read());
	}

	[Fact]
	public async Task TC_REL_21_WithASourceTree_TheStagedReleaseIsNotUsed_NeverBothSources()
	{
		StageHostPending();
		var tree = Path.Combine(_root, "tree");
		Directory.CreateDirectory(tree);

		await Launcher(source: tree, new FakeStarter()).EnsureStartedAsync(DaemonDiscoveryStatus.NoDaemonFile, CancellationToken.None);

		Assert.Equal("old host", File.ReadAllText(Path.Combine(RunFolder, "host", "TessynDesktop.exe")));
		Assert.NotNull(Store.Read());
	}

	[Fact]
	public async Task TC_REL_21_ALockedHostFile_KeepsTheMarker_SoTheNextStartTriesAgain()
	{
		StageHostPending();
		var locked = Path.Combine(RunFolder, "host", "TessynDesktop.exe");
		using var hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);

		await Launcher(source: null, new FakeStarter()).EnsureStartedAsync(DaemonDiscoveryStatus.NoDaemonFile, CancellationToken.None);

		Assert.NotNull(Store.Read());
		Assert.True(Directory.Exists(Path.Combine(Updates, "1.2.0.7", "staging")));
	}
}
