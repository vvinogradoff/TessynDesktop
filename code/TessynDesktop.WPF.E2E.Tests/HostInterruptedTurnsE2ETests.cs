using System.Diagnostics;
using System.Text;
using System.Text.Json;
using TessynDesktop.Client;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.E2E.Tests;

/// <summary>
/// Daemon-level E2E of FR.36 (TC.RCV.50, TC.RCV.51, and TC.RCV.12 from the host log): the BUILT daemon host (<c>TessynDesktop.exe --background</c>) on a temp data root,
/// its <c>ClaudePath</c> pointing at <see cref="HangingClaudeCli"/>. The host process is killed (never the tree, never an orderly stop, so no <c>stoppedBy</c>) and
/// started again on the same data root; the journal records the first run left are what the second run recovers. The recovery starts 15 s after the daemon
/// (<c>Constants.TurnRecovery.StartDelaySeconds</c>), so every wait here is generous and polls; there are no fixed sleeps.
/// Nothing is seeded behind the daemon's back: the sessions, the user turn, the supervisor's turn and the worker (<c>spawn_session</c> through the cmx MCP
/// server, called by the fake as a real supervisor would) all go through TDCP and MCP, so the journal records are the ones the daemon wrote.
/// </summary>
/// <remarks>Created by Claude</remarks>
[Collection("wpf-app-e2e")]
public sealed class HostInterruptedTurnsE2ETests : IDisposable
{
	private static readonly TimeSpan Step = TimeSpan.FromSeconds(90);
	private static readonly TimeSpan Recovery = TimeSpan.FromSeconds(180);

	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-fr36-e2e-" + Guid.NewGuid().ToString("N"));
	private readonly string _work;
	private readonly string _daemonFile;
	private readonly string _instance = "fr36" + Guid.NewGuid().ToString("N")[..8];
	private readonly HangingClaudeCli _claude = new();
	private Process? _host;

	public HostInterruptedTurnsE2ETests()
	{
		Directory.CreateDirectory(_root);
		_work = Path.Combine(Path.GetTempPath(), "tessyn-fr36-work-" + Guid.NewGuid().ToString("N"));   // not under the data root: the daemon refuses a directory inside it
		Directory.CreateDirectory(_work);
		_daemonFile = Path.Combine(_root, "daemon.json");
		File.WriteAllText(Path.Combine(_root, "appsettings.json"), JsonSerializer.Serialize(new { ClaudePath = _claude.ClaudePath }));
	}

	public void Dispose()
	{
		if (_host is { HasExited: false })
			_host.Kill(entireProcessTree: true);
		_host?.Dispose();
		_claude.Dispose();
		// The fake wrote its transcripts where the real CLI does (the default home); nothing else is under this unique slug.
		try
		{
			var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			Directory.Delete(Path.Combine(home, Constants.ClaudeSessions.ClaudeHomeFolderName, Constants.ClaudeSessions.ProjectsFolderName, Constants.ClaudeSessions.BuildProjectSlug(_work)), recursive: true);
		}
		catch (IOException) { }
		catch (UnauthorizedAccessException) { }
		try { Directory.Delete(_work, recursive: true); }
		catch (IOException) { }
		catch (UnauthorizedAccessException) { }
		try { Directory.Delete(_root, recursive: true); }
		catch (IOException) { }
		catch (UnauthorizedAccessException) { }
	}

	[Fact]
	public async Task TC_RCV_50_AWorkerOfASupervisorAndAUserTurnAreResumedAfterTheDaemonIsKilled()
	{
		await StartHostAsync();
		string supervisorId, topId;
		await using (var client = await ConnectAsync())
		{
			var directory = await client.TreeAddDirectoryAsync(_work);
			supervisorId = (await client.TreeCreateSessionAsync(directory.DirectoryId, "Sup")).Session.Id;
			topId = (await client.TreeCreateSessionAsync(directory.DirectoryId, "Top")).Session.Id;
			await client.TurnSendAsync(supervisorId, "SPAWN-WORKER:w1:HANGHERE");
			await client.TurnSendAsync(topId, "HANGHERE a user turn");
		}

		// Sup (blocked in spawn_session), its worker (hanging) and Top (hanging) are all running, and each has a journal record.
		await WaitAsync(() => _claude.Runs().Count >= 3 && JournalFiles().Length >= 3, Step, "three turns running with a journal record each");
		string workerId;
		await using (var client = await ConnectAsync())
		{
			TreeSessionDto? worker = null;
			await WaitAsync(async () =>
			{
				worker = (await client.TreeWorkersAsync(supervisorId)).Workers.FirstOrDefault();
				return worker != null;
			}, Step, "the worker 'w1' in the tree");
			workerId = worker!.Id;
		}

		// A crash: the host dies without an orderly stop; the fakes die with the "PC".
		KillHostAndTheFakes();
		var runsBefore = _claude.Runs().Count;
		await StartHostAsync();

		await using (var client = await ConnectAsync())
		{
			// The SYSTEM line, with the reason of a crash.
			await WaitAsync(async () => (await EntriesAsync(client, topId)).Any(e => e.Content.StartsWith("[Interrupted] This turn stopped at ", StringComparison.Ordinal)
				&& e.Content.Contains("because Tessyn stopped unexpectedly. Resuming it.", StringComparison.Ordinal)), Recovery, "the SYSTEM line on Top");

			// The fake claude is started again with --resume <the id of the first run> and the base prompt, for all three turns.
			await WaitAsync(() => Resumed(runsBefore).Count >= 3, Recovery, "three resumed runs of the fake claude");
			var firstIds = _claude.Runs().Take(runsBefore).Select(r => r.SessionId).ToHashSet();
			Assert.All(Resumed(runsBefore), run =>
			{
				Assert.Contains(run.Resume!, firstIds);
				Assert.StartsWith("[Resumed] Your previous turn was interrupted at ", run.Prompt, StringComparison.Ordinal);
				Assert.Contains("because Tessyn stopped unexpectedly. Continue where you left off.", run.Prompt, StringComparison.Ordinal);
			});

			// The Resumed source on the resumed USER entries (the user turn and the worker's turn).
			await WaitAsync(async () => (await EntriesAsync(client, topId)).Any(e => e.Source == "resumed"), Recovery, "a resumed USER entry on Top");
			await WaitAsync(async () => (await EntriesAsync(client, workerId)).Any(e => e.Source == "resumed"), Recovery, "a resumed USER entry on the worker");

			// The supervisor was resumed knowing its worker is, and it receives the worker's delivery with the note.
			Assert.Contains(Resumed(runsBefore), run => run.Prompt.Contains("Do not send their tasks again: w1.", StringComparison.Ordinal));
			await WaitAsync(async () => (await EntriesAsync(client, supervisorId)).Any(e => e.Content.Contains("Worker 'w1' result (resumed after a restart)", StringComparison.Ordinal)
				&& e.Content.Contains(Constants.Agent.WorkerFinishedPrefix, StringComparison.Ordinal)), Recovery, "the worker's delivery on Sup");
		}

		// TC.RCV.12 from the host log: the scheduler had started, and the recovery's first line comes after it (the elevated-run reconcile logs nothing when it has no runs,
		// so its place between the two is the source order of DaemonHost.Run, which TC.RCV.12's integration test pins).
		var log = ReadLog();
		var scheduler = log.LastIndexOf("SchedulerService started", StringComparison.Ordinal);
		var firstRecovery = log.IndexOf("Turn recovery:", StringComparison.Ordinal);
		Assert.True(scheduler >= 0 && firstRecovery > scheduler, $"Recovery logged before the scheduler started. Log:\n{log}");
	}

	[Fact]
	public async Task TC_RCV_51_AnOrphanedClaudeIsWaitedForAndTheTurnIsResumedOnlyAfterItEnds()
	{
		await StartHostAsync();
		string topId;
		await using (var client = await ConnectAsync())
		{
			var directory = await client.TreeAddDirectoryAsync(_work);
			topId = (await client.TreeCreateSessionAsync(directory.DirectoryId, "Top")).Session.Id;
			// Long enough that it is still running when recovery looks at it (15 s after the second start), short enough to be far below the 120 s limit.
			await client.TurnSendAsync(topId, "ORPHAN-SECONDS:50 an orphan");
		}

		await WaitAsync(() => _claude.Runs().Count >= 1 && JournalFiles().Length >= 1, Step, "the turn running with a journal record");

		// The host dies, the fake claude is left running (Process.Kill without the tree).
		_host!.Kill(entireProcessTree: false);
		Assert.True(_host.WaitForExit(30_000));
		File.Delete(_daemonFile);
		Assert.Null(_claude.OrphanEndedUtc);
		await StartHostAsync();

		// Until the orphan ends there is no second run of the fake.
		await WaitAsync(() =>
		{
			var ended = _claude.OrphanEndedUtc;
			if (ended == null)
				Assert.Single(_claude.Runs());
			return ended != null;
		}, Recovery, "the orphan to end by itself");

		await WaitAsync(() => _claude.Runs().Count >= 2, Recovery, "the resumed run");
		var resumedRuns = _claude.Runs().Where(run => run.Resume != null).ToList();
		Assert.True(resumedRuns.Count == 1, $"Expected one resumed run.\n{Diagnostics()}");
		var resumed = resumedRuns[0];
		Assert.True(resumed.StartedUtc >= _claude.OrphanEndedUtc!.Value, $"The resumed run started at {resumed.StartedUtc:o}, before the orphan ended at {_claude.OrphanEndedUtc:o}");
		Assert.StartsWith("[Resumed] Your previous turn was interrupted at ", resumed.Prompt, StringComparison.Ordinal);

		await using var after = await ConnectAsync();
		await WaitAsync(async () => (await EntriesAsync(after, topId)).Any(e => e.Source == "resumed"), Recovery, "the resumed USER entry");
		Assert.Contains("ended by itself", ReadLog(), StringComparison.Ordinal);
	}

	private List<HangingClaudeRun> Resumed(int runsBefore) => _claude.Runs().Skip(runsBefore).Where(run => run.Resume != null).ToList();

	private string[] JournalFiles()
	{
		var dir = Path.Combine(_root, Constants.TurnRecovery.FolderName);
		return Directory.Exists(dir) ? Directory.GetFiles(dir, "*" + Constants.TurnRecovery.RecordFileExtension) : [];
	}

	private void KillHostAndTheFakes()
	{
		_host!.Kill(entireProcessTree: false);
		Assert.True(_host.WaitForExit(30_000));
		_claude.KillAll();
		File.Delete(_daemonFile);
	}

	private static async Task<IReadOnlyList<SessionEntryDto>> EntriesAsync(ITessynClient client, string nodeId) => (await client.SessionEntriesAsync(nodeId, limit: 200)).Entries;

	private async Task<TessynClient> ConnectAsync()
	{
		var discovered = await new DaemonDiscovery(_daemonFile).DiscoverAsync();
		Assert.Equal(DaemonDiscoveryStatus.Found, discovered.Status);
		var client = new TessynClient(discovered.Daemon!);
		await client.ConnectAsync();
		return client;
	}

	private async Task StartHostAsync()
	{
		var exe = FindHostExe();
		var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)!, RedirectStandardError = true };
		foreach (var argument in new[] { "--background", "--data-root", _root, "--daemon-file", _daemonFile, "--instance", _instance })
			info.ArgumentList.Add(argument);
		// The default profile: the fake writes its transcripts to ~/.claude (as the real CLI would), which is where the daemon looks, whatever the shell running the tests has set.
		info.Environment.Remove("CLAUDE_CONFIG_DIR");
		_host = Process.Start(info)!;
		await WaitAsync(() => File.Exists(_daemonFile) || _host.HasExited, TimeSpan.FromSeconds(60), "daemon.json");
		if (_host.HasExited)
			Assert.Fail($"The host ended with exit code {_host.ExitCode}. Log:\n{ReadLog()}");
	}

	private Task WaitAsync(Func<bool> condition, TimeSpan timeout, string what) => WaitAsync(() => Task.FromResult(condition()), timeout, what);

	private async Task WaitAsync(Func<Task<bool>> condition, TimeSpan timeout, string what)
	{
		var deadline = DateTime.UtcNow + timeout;
		while (DateTime.UtcNow < deadline)
		{
			if (await condition())
				return;
			await Task.Delay(500);
		}

		Assert.Fail($"Timed out after {timeout.TotalSeconds:0} s waiting for {what}.\n{Diagnostics()}");
	}

	/// <summary>What a failure needs: the fake's starts (resume id, first part of the prompt), the journal files, and the log without the import noise.</summary>
	private string Diagnostics()
	{
		var runs = string.Join("\n", _claude.Runs().Select(r => $"  run pid {r.Pid} at {r.StartedUtc:HH:mm:ss.fff} resume={r.Resume ?? "-"} args=[{Trim(r.Args, 120)}] prompt=[{Trim(r.Prompt, 160)}]"));
		var journal = string.Join(", ", JournalFiles().Select(f => Path.GetFileName(f) + " " + Trim(File.ReadAllText(f), 700))) + (File.Exists(Path.Combine(_claude.Dir, "spawn-error.txt")) ? "\nspawn-error.txt: " + File.ReadAllText(Path.Combine(_claude.Dir, "spawn-error.txt")) : "");
		var log = string.Join("\n", ReadLog().Split('\n').Where(l => !l.Contains("ClaudeSessionImportService") && !l.Contains("ClaudeSessionIndexService") && l.Length > 0).TakeLast(150));
		return $"Fake claude runs:\n{runs}\nJournal files: {journal}\nLog (last 150 lines):\n{log}";
	}

	private static string Trim(string text, int max)
	{
		var flat = text.Replace("\r", " ").Replace("\n", " ");
		return flat.Length <= max ? flat : flat[..max] + "...";
	}

	private string ReadLog()
	{
		var dir = Path.Combine(_root, "logs");
		if (!Directory.Exists(dir))
			return "(no log directory)";

		var text = new StringBuilder();
		foreach (var file in Directory.EnumerateFiles(dir).OrderBy(f => f, StringComparer.Ordinal))
		{
			using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			using var reader = new StreamReader(stream);
			text.Append(reader.ReadToEnd());
		}

		return text.ToString();
	}

	private static string FindHostExe()
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
		{
			var bin = Path.Combine(dir.FullName, "TessynDesktop", "bin");
			if (!Directory.Exists(bin))
				continue;

			var newest = Directory.EnumerateFiles(bin, "TessynDesktop.exe", SearchOption.AllDirectories)
				.Where(f => File.Exists(Path.ChangeExtension(f, ".dll")))
				.OrderByDescending(File.GetLastWriteTimeUtc)
				.FirstOrDefault();
			if (newest != null)
				return newest;
		}

		throw new FileNotFoundException("The built TessynDesktop.exe (the daemon host) was not found; build code/TessynDesktop.sln first.");
	}
}
