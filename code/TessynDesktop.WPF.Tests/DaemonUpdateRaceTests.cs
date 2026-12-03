using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.Client;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.Switch;
using TessynDesktop.WPF.Tests.Fakes;

namespace TessynDesktop.WPF.Tests;

/// <summary>FR.32.17 (TC.HS.33-37): only the launcher writes the host folder, after the old host exited and before the new one starts; the restart holds the start guard.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class DaemonUpdateRaceTests : IDisposable
{
	private sealed class ManualTime : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(2026, 12, 2, 8, 0, 0, TimeSpan.Zero);
	}

	private sealed class FakeProcess : IHostProcess
	{
		public bool HasExited { get; set; }

		public void Dispose()
		{
		}
	}

	private sealed class RecordingStarter(List<string> events) : IHostProcessStarter
	{
		public int Starts { get; private set; }

		public IHostProcess? Start(string executable, IReadOnlyList<string> arguments, string workingDirectory, HostStartMode mode)
		{
			Starts++;
			events.Add("start");
			return new FakeProcess();
		}
	}

	private sealed class FakePresence : IHostPresence
	{
		public bool IsHostRunning() => false;
	}

	private sealed class AlwaysListening : IHostExitSignal
	{
		public bool Signal() => true;
	}

	/// <summary>The old host "ends" in this wait; what the connect loop does meanwhile is recorded.</summary>
	private sealed class ConnectLoopWaiter(List<string> events) : IProcessExitWaiter
	{
		public Func<Task>? DuringExit { get; set; }

		public bool Exits { get; set; } = true;

		public async Task<bool> WaitForExitAsync(int pid, TimeSpan timeout, CancellationToken cancellationToken)
		{
			if (DuringExit != null)
				await DuringExit();
			if (Exits)
				events.Add("exited");
			return Exits;
		}
	}

	private sealed class Dialogs : IDialogService
	{
		public bool Answer { get; set; } = true;

		public void CancelPending()
		{
		}

		public Task<bool> ConfirmAsync(ConfirmDialogRequest request) => Task.FromResult(Answer);

		public Task<string?> InputAsync(InputDialogRequest request) => Task.FromResult<string?>(null);

		public Task<string?> ChoiceAsync(ChoiceDialogRequest request) => Task.FromResult<string?>(null);
	}

	private sealed class ClientRestarter : IClientRestarter
	{
		public void RestartClient()
		{
		}
	}

	private sealed class CapturingLogger : ILogger
	{
		public List<(LogLevel Level, string Message)> Entries { get; } = [];

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
			Entries.Add((logLevel, formatter(state, exception)));
	}

	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-race-" + Guid.NewGuid().ToString("N"));
	private readonly List<string> _events = [];

	public DaemonUpdateRaceTests()
	{
		Directory.CreateDirectory(Path.Combine(_root, "[Publish-WPF]", "host"));
		File.WriteAllText(Path.Combine(_root, "[Publish-WPF]", "host", "TessynDesktop.exe"), "exe");
		var build = Path.Combine(_root, "src", "code", "TessynDesktop", "bin", "Debug", "net10.0");
		Directory.CreateDirectory(build);
		File.WriteAllText(Path.Combine(build, "TessynDesktop.dll"), "dll");
	}

	public void Dispose() => TestDirectory.Delete(_root);

	private string RunFolder => Path.Combine(_root, "[Publish-WPF]");

	private DaemonHostLauncher Launcher(RecordingStarter starter, Func<string, string, BuildCopyResult>? copier = null, ILogger? logger = null) =>
		new(RunFolder, Path.Combine(_root, "src"), starter, new FakePresence(), new ManualTime(), TimeSpan.FromSeconds(60), logger ?? NullLogger.Instance,
			copier ?? ((_, _) => { _events.Add("copy"); return new BuildCopyResult(1, 0, 0); }));

	private DaemonRestarter Restarter(DaemonHostLauncher launcher, ConnectLoopWaiter waiter, Dialogs? dialogs = null) =>
		new(null, new NoProbe(), dialogs ?? new Dialogs(), new AlwaysListening(), waiter, new ClientRestarter(), TimeSpan.FromSeconds(7), NullLogger.Instance, launcher: launcher);

	private sealed class NoProbe : IDaemonBuildProbe
	{
		public RunningDaemonBuild? Inspect(int pid) => null;
	}

	[Fact]
	public async Task SwitchRestart_HoldsTheGuard_SoTheConnectLoopStartsNoHostMeanwhile()
	{
		var starter = new RecordingStarter(_events);
		var launcher = Launcher(starter);
		HostLaunchOutcome? meanwhile = null;
		var waiter = new ConnectLoopWaiter(_events) { DuringExit = async () => meanwhile = await launcher.EnsureStartedAsync(DaemonDiscoveryStatus.NoDaemonFile, CancellationToken.None) };

		var outcome = await Restarter(launcher, waiter).SwitchAsync(1, 0, HostStartMode.Normal, CancellationToken.None);

		Assert.Equal(DaemonRestartOutcome.Restarted, outcome);
		Assert.Equal(HostLaunchOutcome.AlreadyStarting, meanwhile);
		Assert.Equal(1, starter.Starts);
	}

	[Fact]
	public async Task StaleBannerRestart_HoldsTheGuard_SoTheConnectLoopStartsNoHostMeanwhile()
	{
		var starter = new RecordingStarter(_events);
		var launcher = Launcher(starter);
		HostLaunchOutcome? meanwhile = null;
		var waiter = new ConnectLoopWaiter(_events) { DuringExit = async () => meanwhile = await launcher.EnsureStartedAsync(DaemonDiscoveryStatus.StaleFile, CancellationToken.None) };

		var outcome = await Restarter(launcher, waiter).RestartAsync(1, 0, CancellationToken.None);

		Assert.Equal(DaemonRestartOutcome.ClientRestarting, outcome);
		Assert.Equal(HostLaunchOutcome.AlreadyStarting, meanwhile);
		Assert.Equal(1, starter.Starts);
	}

	[Fact]
	public async Task AFailedRestart_ReleasesTheGuard()
	{
		var starter = new RecordingStarter(_events);
		var launcher = Launcher(starter);
		var waiter = new ConnectLoopWaiter(_events) { Exits = false };

		var outcome = await Restarter(launcher, waiter).SwitchAsync(1, 0, HostStartMode.Normal, CancellationToken.None);
		var later = await launcher.EnsureStartedAsync(DaemonDiscoveryStatus.NoDaemonFile, CancellationToken.None);

		Assert.Equal(DaemonRestartOutcome.DidNotExit, outcome);
		Assert.Equal(HostLaunchOutcome.Started, later);
	}

	[Fact]
	public async Task ACancelledRestart_NeverHoldsTheGuard()
	{
		var launcher = Launcher(new RecordingStarter(_events));
		var waiter = new ConnectLoopWaiter(_events);

		var outcome = await Restarter(launcher, waiter, new Dialogs { Answer = false }).SwitchAsync(1, 0, HostStartMode.Normal, CancellationToken.None);

		Assert.Equal(DaemonRestartOutcome.Cancelled, outcome);
		Assert.Equal(HostLaunchOutcome.Started, await launcher.EnsureStartedAsync(DaemonDiscoveryStatus.NoDaemonFile, CancellationToken.None));
	}

	[Fact]
	public async Task TheHostFolderIsCopiedOnlyAfterTheOldProcessEnded_ThenTheHostStarts()
	{
		var launcher = Launcher(new RecordingStarter(_events));
		var waiter = new ConnectLoopWaiter(_events);

		await Restarter(launcher, waiter).SwitchAsync(1, 0, HostStartMode.Normal, CancellationToken.None);

		Assert.Equal(["exited", "copy", "start"], _events);
	}

	[Fact]
	public async Task LockedFilesInTheHostFolder_AreLoggedAsAWarningWithTheCount_AndTheHostStillStarts()
	{
		var starter = new RecordingStarter(_events);
		var logger = new CapturingLogger();
		var launcher = Launcher(starter, (_, _) => new BuildCopyResult(10, 3, 0), logger);

		var outcome = await launcher.StartNowAsync(HostStartMode.Normal, CancellationToken.None);

		Assert.Equal(HostLaunchOutcome.Started, outcome);
		Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.StartsWith("3 file(s)", StringComparison.Ordinal));
	}

	[Fact]
	public async Task NoLockedFiles_LogNoWarning()
	{
		var logger = new CapturingLogger();
		var launcher = Launcher(new RecordingStarter(_events), logger: logger);

		await launcher.StartNowAsync(HostStartMode.Normal, CancellationToken.None);

		Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Warning);
	}

	[Fact]
	public void TheUpdateScriptsStartWithoutAWindow()
	{
		var info = PowerShellScriptLauncher.CreateStartInfo(@"C:\Temp\update.ps1");

		Assert.False(info.UseShellExecute);
		Assert.True(info.CreateNoWindow);
		Assert.Contains("-WindowStyle Hidden", info.Arguments);
		Assert.Contains("update.ps1", info.Arguments);
	}

	[Fact]
	public void AHiddenScriptRun_StillWritesItsResultFile()
	{
		var script = Path.Combine(_root, "hidden.ps1");
		var result = Path.Combine(_root, "result.txt");
		File.WriteAllText(script, $"Set-Content -LiteralPath '{result}' -Value 'ok'", new System.Text.UTF8Encoding(true));

		new PowerShellScriptLauncher().Start(script);

		var deadline = DateTime.UtcNow.AddSeconds(30);
		while (!File.Exists(result) && DateTime.UtcNow < deadline)
			Thread.Sleep(100);
		Assert.True(File.Exists(result), "the hidden script did not write its result file");
	}
}
