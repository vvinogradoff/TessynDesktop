using System.Diagnostics;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Tests.Client;
using TessynDesktop.Tests.Services;
using static TessynDesktop.Tests.Services.RemoteTestHelpers;

namespace TessynDesktop.WPF.E2E.Tests;

/// <summary>
/// TC.SCH.22 (FR.14.18), end to end: the BUILT WPF app against a real loopback daemon with the real tree mutation service and scheduler. The Delete icon of the session
/// header is pressed, the question is answered from the <c>--test-dialog</c> script (the log line of a confirmation carries its message) and the outcome is read from the
/// daemon's registry and scheduler.
/// </summary>
/// <remarks>Created by Claude</remarks>
[Collection("wpf-app-e2e")]
public sealed class WpfScheduledDeleteE2ETests : IDisposable
{
	private const string Note = "Slack watcher";
	private const string SessionName = "Watching session";

	private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
	private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);

	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-wpf-scheddel-e2e-" + Guid.NewGuid().ToString("N"));
	private readonly RemoteSessionEnv _env = new();
	private readonly ClientTestHost _host;
	private readonly AppProcessHarness _app;
	private readonly UiAutomationClicker _clicker = new();
	private readonly UiAutomationTree _rows = new();
	private readonly SchedulerService _scheduler;
	private readonly SessionNodeModel _watching;

	public WpfScheduledDeleteE2ETests()
	{
		Directory.CreateDirectory(_root);

		_env.Files.Set(_env.Session.FileName, [User("hello", 0), Assistant("hi", 1, "claude-opus-5-5", "high")]);
		_watching = _env.Registry.AddSession(_env.Directory, SessionName);
		_env.Files.Set(_watching.FileName, [User("a question", 0), Assistant("an answer", 1, "claude-opus-5-5", "high")]);

		_scheduler = new SchedulerService(_env.Settings, new FakeTurnService(), _env.Registry);   // never started: nothing fires during a test
		_scheduler.AddSchedule(new ScheduleModel
		{
			ScheduleId = "sched-delete", TargetNodeId = _watching.NodeId, Kind = ScheduleKind.At, Note = Note, Prompt = "look again",
			FireAtUtc = DateTimeOffset.UtcNow.AddDays(1),
		});

		var activity = new ActivityByNodeService();
		var states = new SessionStateBuilder(_env.Registry, TestEngines.Claude(_env.Streaming), _env.Attention, activity, scheduler: _scheduler);
		var versions = new TreeVersionTracker();
		_env.Registry.TreeChanged += (_, e) =>
		{
			if (e.Kind != TreeChangeKind.DaemonMutation && e.Kind != TreeChangeKind.SessionIsRunningChanged)
				versions.Increment();
			else if (e.Kind == TreeChangeKind.DaemonMutation)
				_host!.Bus.Publish(RemoteProtocol.Events.TreeChanged, new TreeChangedPayload(versions.Current));
		};
		var tree = new TreeRemoteRpcModule(new RemoteTreeReader(_env.Settings), _env.Registry, states, activity, versions,
			new FakeDirectoryLabelService(), new InProcFakeIndexService(), new FakeSessionSearchService());
		var mutation = new TreeMutationService(_env.Registry, _env.Settings, new FakeDirectoryLabelService(), new FakeDirectoryGitOrigins(), scheduler: _scheduler, sessionFiles: _env.Files);
		_host = new ClientTestHost((run, log) => new TdcpDispatcher([
			new ClientRpcModule(runInfo: run, eventLog: log, treeMutation: mutation), _env.Module, tree, new TreeMutationRpcModule(mutation)]));

		var tokens = new TdcpTokenStore(Path.Combine(_root, "tdcp-token.dat"));
		tokens.Save(ClientTestHost.Token);
		var daemonFile = Path.Combine(_root, "daemon.json");
		new DaemonDiscoveryFile(_host.RunInfo, tokens, daemonFile).Write(_host.Port);

		var clients = Directory.CreateDirectory(Path.Combine(_root, "clients"));
		File.WriteAllText(Path.Combine(clients.FullName, "wpf.json"),
			$"{{\"lastSelectedNodeId\":\"{_env.Session.NodeId}\",\"expandedNodeIds\":[\"{_env.Directory.NodeId}\"]}}");
		_app = new AppProcessHarness(_root, daemonFile);
	}

	public void Dispose()
	{
		_host.Dispose();
		_env.Dispose();
		try
		{
			Directory.Delete(_root, recursive: true);
		}
		catch (IOException)
		{
			// WebView2 helper processes can hold the data folder for a moment; the folder is in %TEMP%.
		}
	}

	private bool SessionExists()
	{
		lock (_env.Settings.SyncRoot)
			return _env.Directory.Sessions.Any(s => s.NodeId == _watching.NodeId);
	}

	[Fact]
	public async Task Deleting_a_session_with_a_schedule_lists_it_and_confirming_removes_both()
	{
		using var process = _app.Start("--test-dialog", "cancel", "--test-dialog", "accept");
		try
		{
			Assert.True(await _app.WaitForLogAsync(process, StartTimeout, "Connected to daemon run", "Tree loaded:", $"Session {_env.Session.NodeId} opened"), "The app did not connect. Log:\n" + _app.ReadLog());
			Assert.True(await _rows.SelectAsync(process, SessionName, StepTimeout), "The row was not found. Log:\n" + _app.ReadLog());
			Assert.True(await _app.WaitForLogAsync(process, StepTimeout, $"Session {_watching.NodeId} opened"), "The session was not opened. Log:\n" + _app.ReadLog());

			Assert.True(await _clicker.ClickAsync(process, "Delete session", StepTimeout), "The delete icon was not found. Log:\n" + _app.ReadLog());
			Assert.True(await _app.WaitForLogAsync(process, StepTimeout, "dialog 'Delete' (\"Confirm\") answered with cancel"), "The delete was not asked about. Log:\n" + _app.ReadLog());
			var asked = _app.ReadLog();
			Assert.Contains("It has 1 schedule(s), which will be removed too:", asked);
			Assert.Contains(Note + " (", asked);
			Assert.True(SessionExists(), "Cancel deleted the session");
			Assert.Single(_scheduler.GetSchedules(_watching.NodeId));

			Assert.True(await _clicker.ClickAsync(process, "Delete session", StepTimeout), "The delete icon was not found. Log:\n" + _app.ReadLog());
			Assert.True(await _rows.WaitForRowAsync(process, SessionName, shouldExist: false, StepTimeout), "The row did not go away. Log:\n" + _app.ReadLog());

			var deadline = DateTime.UtcNow + StepTimeout;
			while (DateTime.UtcNow < deadline && (SessionExists() || _scheduler.GetSchedules(_watching.NodeId).Count > 0))
				await Task.Delay(100);
			Assert.False(SessionExists(), "The daemon still has the session");
			Assert.Empty(_scheduler.GetSchedules(_watching.NodeId));

			var log = _app.ReadLog();
			Assert.DoesNotContain("[ERR]", log);
			Assert.DoesNotContain("[FTL]", log);
		}
		finally
		{
			_app.Stop(process);
		}
	}
}
