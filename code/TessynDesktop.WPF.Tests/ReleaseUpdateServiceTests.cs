using System.ComponentModel;
using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.WPF.Switch;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Tests;

/// <summary>FR.35 / UC.REL.01 / TC.REL: the update source "GitHub releases": the notice, the download, the install scripts and the pending-release marker.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ReleaseUpdateServiceTests : IDisposable
{
	private const string Version = "1.2.0.7";

	private sealed class RecordingLauncher : IUpdateScriptLauncher
	{
		public List<string> Scripts { get; } = [];

		public void Start(string scriptPath) => Scripts.Add(scriptPath);
	}

	private sealed class FixedPresence(bool running) : IHostPresence
	{
		public bool IsHostRunning() => running;
	}

	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-release-svc-" + Guid.NewGuid().ToString("N"));
	private readonly RecordingLauncher _launcher = new();
	private readonly UpdateNoticeViewModel _notice = new();
	private readonly List<ReleaseUpdateService> _services = [];
	private int _shutdowns;

	public ReleaseUpdateServiceTests()
	{
		Directory.CreateDirectory(ScriptDir);
		Directory.CreateDirectory(RunFolder);
	}

	public void Dispose()
	{
		foreach (var service in _services)
			service.Dispose();

		TestDirectory.Delete(_root);
	}

	private string ScriptDir => Path.Combine(_root, "scripts");

	private string RunFolder => Path.Combine(_root, "[Publish-WPF]");

	private string Updates => Path.Combine(_root, "updates");

	private PendingReleaseStore Store => new(Updates, NullLogger.Instance);

	private string ResultPath => Path.Combine(ScriptDir, Constants.Switch.UpdateResultFileName);

	private ReleaseUpdateService Create(FakeHttpHandler? handler = null, string current = "1.2.0.5", bool hostRunning = false)
	{
		var http = new HttpClient(handler ?? ReleaseFixtures.Server(Version, ReleaseFixtures.Zip(ReleaseFixtures.ValidEntries)));
		var service = new ReleaseUpdateService(new GitHubReleaseChecker(http, NullLogger.Instance), new ReleaseStager(http, Store, NullLogger.Instance), Store,
			new WpfSelfUpdater(RunFolder, null, _launcher, ScriptDir, NullLogger.Instance, new FixedPresence(hostRunning)), _notice, new ImmediateUiDispatcher(),
			["--foo"], () => _shutdowns++, TimeSpan.FromHours(6), 4711, new Version(current), NullLogger.Instance);
		_services.Add(service);
		return service;
	}

	/// <summary>A staged release on disk with its marker.</summary>
	private PendingRelease Stage(PendingReleaseState state = PendingReleaseState.Staged, bool hostIncluded = false, bool complete = true)
	{
		var staging = Path.Combine(Updates, Version, "staging");
		Directory.CreateDirectory(Path.Combine(staging, "host"));
		if (complete)
		{
			File.WriteAllText(Path.Combine(staging, "TessynDesktop.WPF.exe"), "client");
			File.WriteAllText(Path.Combine(staging, "host", "TessynDesktop.exe"), "host");
		}

		var marker = new PendingRelease(Version, staging, state, hostIncluded);
		Store.Write(marker);
		return marker;
	}

	// ---- the source rule ----

	[Fact]
	public void TC_REL_10_NoSourceLocation_OrOneWithoutAWpfBuild_MeansGitHubReleases()
	{
		Assert.Equal(UpdateSource.GitHubReleases, UpdateSourceSelector.Select(null));
		Assert.Equal(UpdateSource.GitHubReleases, UpdateSourceSelector.Select("  "));
		Assert.Equal(UpdateSource.GitHubReleases, UpdateSourceSelector.Select(Path.Combine(_root, "no-such-tree")));
		Directory.CreateDirectory(Path.Combine(_root, "empty-tree", "code"));
		Assert.Equal(UpdateSource.GitHubReleases, UpdateSourceSelector.Select(Path.Combine(_root, "empty-tree")));
	}

	[Fact]
	public void TC_REL_10_ASourceTreeWithAWpfBuild_MeansTheSourceTree_NeverBoth()
	{
		var build = Path.Combine(_root, "tree", "code", "TessynDesktop.WPF", "bin", "Debug", "net10.0-windows10.0.17763.0");
		Directory.CreateDirectory(build);
		File.WriteAllText(Path.Combine(build, "TessynDesktop.WPF.dll"), "x");

		Assert.Equal(UpdateSource.SourceTree, UpdateSourceSelector.Select(Path.Combine(_root, "tree")));
	}

	[Fact]
	public void TC_REL_10_TheUpdateIsOffInTestEnvironments_LikeTheSourceTreeUpdate()
	{
		// ServiceRegistration creates an update source only when options.IsRealEnvironment (and the run folder is no build output); SelfUpdateEnabled adds --no-self-update.
		Assert.False(Infrastructure.StartupOptions.Parse(["--test-window"]).IsRealEnvironment);
		Assert.False(Infrastructure.StartupOptions.Parse(["--data-root", Path.Combine(_root, "dr")]).IsRealEnvironment);
		Assert.False(Infrastructure.StartupOptions.Parse(["--daemon-file", Path.Combine(_root, "d.json")]).IsRealEnvironment);
		Assert.False(Infrastructure.StartupOptions.Parse(["--no-self-update"]).SelfUpdateEnabled);
	}

	// ---- the notice ----

	[Fact]
	public async Task TC_REL_14_ANewerRelease_ShowsTheNoticeWithDownloadAndInstall()
	{
		var service = Create();

		await service.CheckNowAsync(CancellationToken.None);

		Assert.True(_notice.IsVisible);
		Assert.Equal(UpdateNoticeState.ReleaseAvailable, _notice.State);
		Assert.Equal("A new release is available (1.2.0.7).", _notice.Text);
		Assert.Equal("Download and Install", _notice.LinkText);
		Assert.True(_notice.IsLinkVisible);
	}

	[Theory]
	[InlineData("1.2.0.7")]   // the same
	[InlineData("1.2.0.9")]   // older than this client
	public async Task TC_REL_13_ASameOrOlderRelease_ShowsNothing(string current)
	{
		var service = Create(current: current);

		await service.CheckNowAsync(CancellationToken.None);

		Assert.False(_notice.IsVisible);
	}

	[Fact]
	public async Task TC_REL_13_ALocalBuildIsOlderThanAnyRelease_ButAThreePartVersionIsNormalised()
	{
		await Create(current: "1.2.0.0").CheckNowAsync(CancellationToken.None);
		Assert.True(_notice.IsVisible);

		var other = new UpdateNoticeViewModel();
		var http = new HttpClient(ReleaseFixtures.Server(Version, []));
		var service = new ReleaseUpdateService(new GitHubReleaseChecker(http, NullLogger.Instance), new ReleaseStager(http, Store, NullLogger.Instance), Store,
			new WpfSelfUpdater(RunFolder, null, _launcher, ScriptDir, NullLogger.Instance), other, new ImmediateUiDispatcher(), [], () => { }, TimeSpan.FromHours(6), 1, new Version(1, 2, 0), NullLogger.Instance);
		await service.CheckNowAsync(CancellationToken.None);
		Assert.True(other.IsVisible);   // 1.2.0 is 1.2.0.0, older than 1.2.0.7
		service.Dispose();
	}

	[Fact]
	public async Task TC_REL_11_AnErrorOrNoNetwork_ShowsNothing_AndRaisesChecked()
	{
		var service = Create(new FakeHttpHandler(_ => throw new HttpRequestException("offline")));
		var checks = 0;
		service.Checked += () => checks++;

		await service.CheckNowAsync(CancellationToken.None);

		Assert.False(_notice.IsVisible);
		Assert.Equal(1, checks);   // the stale-daemon banner is evaluated after every check
	}

	[Fact]
	public async Task TC_REL_13_TheCompareIsNumeric_1209IsOlderThan12010()
	{
		var service = Create(ReleaseFixtures.Server("1.2.0.10", []), current: "1.2.0.9");

		await service.CheckNowAsync(CancellationToken.None);

		Assert.True(_notice.IsVisible);
		Assert.Equal("A new release is available (1.2.0.10).", _notice.Text);
	}

	[Fact]
	public async Task TC_REL_12_TheLoopChecksAtStart_ThenAgainEveryInterval()
	{
		var checks = 0;
		var handler = new FakeHttpHandler(_ =>
		{
			Interlocked.Increment(ref checks);
			return ReleaseFixtures.Json(ReleaseFixtures.ReleaseJson(Version));
		});
		var http = new HttpClient(handler);
		using var service = new ReleaseUpdateService(new GitHubReleaseChecker(http, NullLogger.Instance), new ReleaseStager(http, Store, NullLogger.Instance), Store,
			new WpfSelfUpdater(RunFolder, null, _launcher, ScriptDir, NullLogger.Instance), new UpdateNoticeViewModel(), new ImmediateUiDispatcher(), [], () => { },
			TimeSpan.FromMilliseconds(30), 1, new Version(1, 2, 0, 5), NullLogger.Instance);

		service.Start();
		var deadline = DateTime.UtcNow.AddSeconds(10);
		while (Volatile.Read(ref checks) < 3 && DateTime.UtcNow < deadline)
			await Task.Delay(20);
		service.OnExit();

		Assert.True(Volatile.Read(ref checks) >= 3);
	}

	[Fact]
	public async Task TC_REL_12_TheLoopChecksAtStart()
	{
		var service = Create();

		service.Start();
		var deadline = DateTime.UtcNow.AddSeconds(10);
		while (!_notice.IsVisible && DateTime.UtcNow < deadline)
			await Task.Delay(20);

		Assert.True(_notice.IsVisible);
		service.OnExit();   // stops the loop
	}

	// ---- download and install ----

	[Fact]
	public async Task TC_REL_15_DownloadAndInstall_ShowsDownloading_ThenTheReadyNoticeWithRestartNow()
	{
		var service = Create();
		await service.CheckNowAsync(CancellationToken.None);
		var states = new List<(UpdateNoticeState State, string Text, bool Link)>();
		_notice.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(UpdateNoticeViewModel.State))
				states.Add((_notice.State, _notice.Text, _notice.IsLinkVisible));
		};

		await service.DownloadAsync(CancellationToken.None);

		Assert.Contains(states, s => s.State == UpdateNoticeState.Downloading && s.Text == "Downloading 1.2.0.7…" && !s.Link);
		Assert.Equal(UpdateNoticeState.Ready, _notice.State);
		Assert.True(_notice.IsVisible);
		Assert.Equal("A newer build is ready — it is installed when you close Tessyn.", _notice.Text);
		Assert.Equal("Restart now", _notice.LinkText);
		Assert.True(service.IsReady);
		Assert.Equal(PendingReleaseState.Staged, Store.Read()!.State);
	}

	[Fact]
	public async Task TC_REL_14_TheLink_StartsTheDownload_OffTheCallersThread()
	{
		var service = Create();
		await service.CheckNowAsync(CancellationToken.None);

		_notice.LinkCommand.Execute(null);

		var deadline = DateTime.UtcNow.AddSeconds(15);
		while (_notice.State != UpdateNoticeState.Ready && DateTime.UtcNow < deadline)
			await Task.Delay(20);

		Assert.Equal(UpdateNoticeState.Ready, _notice.State);
	}

	[Fact]
	public async Task TC_REL_16_AFailedDownload_ShowsTheReasonWithRetry_AndRetryCanSucceed()
	{
		var corrupt = true;
		var zip = ReleaseFixtures.Zip(ReleaseFixtures.ValidEntries);
		var service = Create(ReleaseFixtures.Server(Version, zip, corrupt: () => corrupt));
		await service.CheckNowAsync(CancellationToken.None);

		await service.DownloadAsync(CancellationToken.None);

		Assert.Equal(UpdateNoticeState.DownloadFailed, _notice.State);
		Assert.Equal("The download of 1.2.0.7 failed: the checksum does not match.", _notice.Text);
		Assert.Equal("Retry", _notice.LinkText);
		Assert.True(_notice.IsLinkVisible);
		Assert.False(service.IsReady);
		Assert.Null(Store.Read());

		corrupt = false;
		await service.DownloadAsync(CancellationToken.None);   // what Retry does

		Assert.Equal(UpdateNoticeState.Ready, _notice.State);
		Assert.True(service.IsReady);
	}

	[Fact]
	public async Task TC_REL_19_RestartNow_CopiesTheStagingFolder_WithoutTheTimestampTest_ThenRestarts()
	{
		var service = Create();
		await service.CheckNowAsync(CancellationToken.None);
		await service.DownloadAsync(CancellationToken.None);
		var staging = Path.Combine(Updates, Version, "staging");
		File.WriteAllText(Path.Combine(RunFolder, "TessynDesktop.WPF.exe"), "old but NEWER than the staged files");
		foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
			File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddYears(-1));

		_notice.LinkCommand.Execute(null);   // Ready: the link is "Restart now"

		var script = File.ReadAllText(Assert.Single(_launcher.Scripts));
		Assert.Contains($"$source = '{staging}'", script);
		Assert.Contains($"$dest = '{RunFolder}'", script);
		Assert.Contains("[System.Diagnostics.Process]::Start($psi)", script);
		Assert.Contains("--no-self-update --foo", script);
		Assert.DoesNotContain("/XD", script);   // no host runs: the host folder is copied too
		Assert.Equal(1, _shutdowns);
		Assert.Equal(new PendingRelease(Version, staging, PendingReleaseState.Installing, HostIncluded: true), Store.Read());
	}

	[Fact]
	public async Task TC_REL_20_WhileTheHostRuns_TheHostFolderIsLeftOutOfTheCopy()
	{
		var service = Create(hostRunning: true);
		await service.CheckNowAsync(CancellationToken.None);
		await service.DownloadAsync(CancellationToken.None);
		var staging = Path.Combine(Updates, Version, "staging");

		service.RestartNow();

		var script = File.ReadAllText(Assert.Single(_launcher.Scripts));
		Assert.Contains($"/XD '{Path.Combine(staging, "host")}'", script);
		Assert.False(Store.Read()!.HostIncluded);
	}

	[Fact]
	public async Task TC_REL_19_OnExit_AStagedReleaseIsCopiedWithoutRestarting()
	{
		var service = Create();
		await service.CheckNowAsync(CancellationToken.None);
		await service.DownloadAsync(CancellationToken.None);

		Assert.Equal(SelfUpdateOutcome.CopyScheduledOnExit, service.OnExit());

		var script = File.ReadAllText(Assert.Single(_launcher.Scripts));
		Assert.Contains(Path.Combine(Updates, Version, "staging"), script);
		Assert.DoesNotContain("Process]::Start", script);
		Assert.Equal(0, _shutdowns);
		Assert.Equal(PendingReleaseState.Installing, Store.Read()!.State);
	}

	[Fact]
	public void TC_REL_19_OnExit_NothingStaged_StartsNoScript_AndAfterRestartNowNoSecondScriptRuns()
	{
		var service = Create();
		Assert.Equal(SelfUpdateOutcome.NothingToCopy, service.OnExit());
		Assert.Empty(_launcher.Scripts);

		Stage();
		var second = Create();
		second.Reconcile();
		second.RestartNow();
		Assert.Equal(SelfUpdateOutcome.Disabled, second.OnExit());
		Assert.Single(_launcher.Scripts);
	}

	[Fact]
	public async Task TC_REL_19_TheExitScript_CopiesTheClientFiles_AndLeavesTheExcludedHostFolderAlone()
	{
		var staging = Path.Combine(_root, "stage");
		Directory.CreateDirectory(Path.Combine(staging, "host"));
		File.WriteAllText(Path.Combine(staging, "TessynDesktop.WPF.exe"), "new client");
		File.WriteAllText(Path.Combine(staging, "host", "TessynDesktop.exe"), "new host");
		Directory.CreateDirectory(Path.Combine(RunFolder, "host"));
		File.WriteAllText(Path.Combine(RunFolder, "host", "TessynDesktop.exe"), "old host");
		var result = Path.Combine(ScriptDir, "real-result.txt");

		await RunScriptAsync(WpfSelfUpdater.BuildExitScript([(staging, RunFolder)], ExitedProcessId(), result, [0], [Path.Combine(staging, "host")]));

		Assert.Equal("new client", File.ReadAllText(Path.Combine(RunFolder, "TessynDesktop.WPF.exe")));
		Assert.Equal("old host", File.ReadAllText(Path.Combine(RunFolder, "host", "TessynDesktop.exe")));
		Assert.Equal("ok", File.ReadAllText(result).Trim());
	}

	// ---- the pending-release marker ----

	[Fact]
	public void TC_REL_18_AnInstalledRelease_WithTheHostCopied_IsForgotten_AndItsStagingDeleted()
	{
		Stage(PendingReleaseState.Installing, hostIncluded: true);
		File.WriteAllText(ResultPath, "ok");
		var service = Create(current: Version);

		service.Reconcile();

		Assert.Null(Store.Read());
		Assert.False(Directory.Exists(Path.Combine(Updates, Version)));
		Assert.False(_notice.IsVisible);
		Assert.False(File.Exists(ResultPath));
	}

	[Fact]
	public void TC_REL_18_AnInstalledRelease_WhoseHostWasRunning_KeepsItsStagingForTheNextHostStart()
	{
		var marker = Stage(PendingReleaseState.Installing, hostIncluded: false);
		var service = Create(current: Version);

		service.Reconcile();

		Assert.Equal(marker with { State = PendingReleaseState.HostPending }, Store.Read());
		Assert.True(Directory.Exists(marker.Staging));
	}

	[Fact]
	public void TC_REL_18_AFailedCopy_KeepsTheStaging_AndOffersRestartNowAgain()
	{
		var marker = Stage(PendingReleaseState.Installing, hostIncluded: true);
		File.WriteAllText(ResultPath, "failed: robocopy exit code 16");
		var service = Create(current: "1.2.0.5");

		service.Reconcile();

		Assert.Equal(marker with { State = PendingReleaseState.Staged }, Store.Read());
		Assert.True(Directory.Exists(marker.Staging));
		Assert.True(_notice.IsVisible);
		Assert.Equal(UpdateNoticeState.Ready, _notice.State);
		Assert.True(service.IsReady);
	}

	[Fact]
	public void TC_REL_18_AnInstallThatNeverRan_IsOfferedAgain()
	{
		Stage(PendingReleaseState.Installing, hostIncluded: true);   // no result file, and the client is still the old one
		var service = Create(current: "1.2.0.5");

		service.Reconcile();

		Assert.True(service.IsReady);
		Assert.Equal(PendingReleaseState.Staged, Store.Read()!.State);
	}

	[Fact]
	public void TC_REL_18_AStagedReleaseFromAnEarlierRun_ShowsTheReadyNoticeAtStart()
	{
		Stage();
		var service = Create(current: "1.2.0.5");

		service.Reconcile();

		Assert.True(_notice.IsVisible);
		Assert.Equal("Restart now", _notice.LinkText);
		Assert.True(service.IsReady);
	}

	[Fact]
	public void TC_REL_18_AStagedReleaseThatIsNoLongerNewer_OrIsIncomplete_IsDeleted()
	{
		Stage();
		Create(current: "1.2.0.9").Reconcile();
		Assert.Null(Store.Read());
		Assert.False(Directory.Exists(Path.Combine(Updates, Version)));

		Stage(complete: false);
		var service = Create(current: "1.2.0.5");
		service.Reconcile();
		Assert.Null(Store.Read());
		Assert.False(service.IsReady);
		Assert.False(_notice.IsVisible);
	}

	// ---- the notice view model ----

	[Fact]
	public void TC_REL_14_TheLink_DoesWhatTheStateSays()
	{
		var downloads = 0;
		var restarts = 0;
		var notice = new UpdateNoticeViewModel { DownloadHandler = () => downloads++, RestartHandler = () => restarts++ };

		notice.Show(UpdateNoticeState.ReleaseAvailable, Version);
		notice.LinkCommand.Execute(null);
		notice.Show(UpdateNoticeState.DownloadFailed, Version, "x");
		notice.LinkCommand.Execute(null);
		notice.Show(UpdateNoticeState.Ready, Version);
		notice.LinkCommand.Execute(null);

		Assert.Equal(2, downloads);
		Assert.Equal(1, restarts);
	}

	[Fact]
	public void TC_REL_14_TheTextAndLinkFollowTheState_AndTheTextRaisesChanged()
	{
		var notice = new UpdateNoticeViewModel();
		var changed = new List<string?>();
		((INotifyPropertyChanged)notice).PropertyChanged += (_, e) => changed.Add(e.PropertyName);
		Assert.Equal("A newer build is ready — it is installed when you close Tessyn.", notice.Text);   // the source-tree default is unchanged

		notice.Show(UpdateNoticeState.DownloadFailed, "1.2.0.8", "the download did not complete");

		Assert.Equal("The download of 1.2.0.8 failed: the download did not complete.", notice.Text);
		Assert.Equal("Retry", notice.LinkText);
		Assert.Contains(nameof(UpdateNoticeViewModel.Text), changed);
		Assert.Contains(nameof(UpdateNoticeViewModel.LinkText), changed);

		notice.Hide();
		Assert.False(notice.IsVisible);
	}

	private async Task<string> RunScriptAsync(string script)
	{
		var scriptPath = Path.Combine(ScriptDir, "run-" + Guid.NewGuid().ToString("N") + ".ps1");
		File.WriteAllText(scriptPath, script, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
		using var powershell = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{scriptPath}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
		var output = await powershell.StandardOutput.ReadToEndAsync() + await powershell.StandardError.ReadToEndAsync();
		await powershell.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(90)).Token);
		return output;
	}

	private static int ExitedProcessId()
	{
		using var finished = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c exit") { CreateNoWindow = true, UseShellExecute = false })!;
		finished.WaitForExit();
		return finished.Id;
	}
}
