using System.Diagnostics;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Tests.Client;
using TessynDesktop.Tests.Services;
using static TessynDesktop.Tests.Services.RemoteTestHelpers;

namespace TessynDesktop.WPF.E2E.Tests;

/// <summary>
/// End to end for a re-parented session in the WPF client (FR.15.24 <c>move_session</c>, TC.15.14, UC.15.5/UC.15.6): the BUILT WPF app against a real loopback daemon with the real tree
/// module and registry. The test sets what a move sets (<c>SupervisorNodeId</c>, <c>OrchestrationDepth</c>) and raises the events a move raises (<c>RaiseTreeModified</c>, then
/// <c>RaiseDaemonTreeMutation</c>, which the stand-in publisher turns into <c>tree.changed</c>). Rows are told apart by their order: a supervisor's open worker list follows the
/// supervisor's row, and the top-level sessions follow it in registration order.
/// </summary>
/// <remarks>Created by Claude</remarks>
[Collection("wpf-app-e2e")]
public sealed class WpfMoveSessionE2ETests : IDisposable
{
	private const string Main = "Main session";
	private const string WorkerA = "Worker A";
	private const string WorkerB = "Worker B";
	private const string Tail = "Tail session";
	private const string Loose = "Loose session";

	private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
	private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);

	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-wpf-move-e2e-" + Guid.NewGuid().ToString("N"));
	private readonly RemoteSessionEnv _env = new();
	private readonly ClientTestHost _host;
	private readonly AppProcessHarness _app;
	private readonly UiAutomationTree _rows = new();
	private readonly SessionNodeModel _supervisor;
	private readonly SessionNodeModel _workerA;
	private readonly SessionNodeModel _workerB;
	private readonly SessionNodeModel _loose;

	public WpfMoveSessionE2ETests()
	{
		Directory.CreateDirectory(_root);
		_env.Files.Set(_env.Session.FileName, [User("hello", 0), Assistant("hi", 1, "claude-opus-5-5", "high")]);

		// proj: Main, Supervisor (expanded, workers A and B), Tail, Loose. Top-level order: Main, Supervisor, Tail, Loose.
		_supervisor = _env.Registry.AddSession(_env.Directory, "Supervisor");
		_workerA = _env.Registry.AddSession(_env.Directory, WorkerA);
		_workerB = _env.Registry.AddSession(_env.Directory, WorkerB);
		_workerA.SupervisorNodeId = _supervisor.NodeId;
		_workerA.OrchestrationDepth = 1;
		_workerB.SupervisorNodeId = _supervisor.NodeId;
		_workerB.OrchestrationDepth = 1;
		_env.Registry.AddSession(_env.Directory, Tail);
		_loose = _env.Registry.AddSession(_env.Directory, Loose);

		var activity = new ActivityByNodeService();
		var states = new SessionStateBuilder(_env.Registry, TestEngines.Claude(_env.Streaming), _env.Attention, activity);
		var versions = new TreeVersionTracker();
		// What the daemon's notification publisher does: a structural change of the tree is a new tree version, and tree.changed follows the daemon-mutation event.
		_env.Registry.TreeChanged += (_, e) =>
		{
			if (e.Kind != TreeChangeKind.DaemonMutation && e.Kind != TreeChangeKind.SessionIsRunningChanged)
				versions.Increment();
			else if (e.Kind == TreeChangeKind.DaemonMutation)
				_host!.Bus.Publish(RemoteProtocol.Events.TreeChanged, new TreeChangedPayload(versions.Current));
		};
		var tree = new TreeRemoteRpcModule(new RemoteTreeReader(_env.Settings), _env.Registry, states, activity, versions,
			new FakeDirectoryLabelService(), new InProcFakeIndexService(), new FakeSessionSearchService());
		_host = new ClientTestHost((run, log) => new TdcpDispatcher([new ClientRpcModule(runInfo: run, eventLog: log), _env.Module, tree]));

		var tokens = new TdcpTokenStore(Path.Combine(_root, "tdcp-token.dat"));
		tokens.Save(ClientTestHost.Token);
		var daemonFile = Path.Combine(_root, "daemon.json");
		new DaemonDiscoveryFile(_host.RunInfo, tokens, daemonFile).Write(_host.Port);

		// Client state as a previous run left it: the directory and the supervisor expanded, the main session selected.
		var clients = Directory.CreateDirectory(Path.Combine(_root, "clients"));
		File.WriteAllText(Path.Combine(clients.FullName, "wpf.json"),
			$"{{\"lastSelectedNodeId\":\"{_env.Session.NodeId}\",\"expandedNodeIds\":[\"{_env.Directory.NodeId}\",\"{_supervisor.NodeId}\"]}}");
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

	private async Task<Process> StartAsync()
	{
		var process = _app.Start();
		var ready = await _app.WaitForLogAsync(process, StartTimeout, "Connected to daemon run", "Tree loaded:", $"Session {_env.Session.NodeId} opened");
		Assert.True(ready, "The app did not connect and load the tree. Log:\n" + _app.ReadLog());
		return process;
	}

	private async Task AssertOrderAsync(Process process, string what, params string[] names)
	{
		Assert.True(await _rows.WaitForOrderAsync(process, names, StepTimeout), $"{what}: the rows never came in the order {string.Join(" > ", names)}. Log:\n" + _app.ReadLog());
	}

	/// <summary>What a move does to the tree, then the events it raises (FR.15.24).</summary>
	private void Move(SessionNodeModel node, SessionNodeModel? under)
	{
		lock (_env.Settings.SyncRoot)
		{
			node.SupervisorNodeId = under?.NodeId;
			node.OrchestrationDepth = under == null ? 0 : under.OrchestrationDepth + 1;
		}

		_env.Settings.Save();
		_env.Registry.RaiseTreeModified();
		_env.Registry.RaiseDaemonTreeMutation();
	}

	[Fact]
	public async Task A_top_level_session_moved_under_an_expanded_supervisor_shows_under_it_and_leaves_the_top_level_rows()
	{
		using var process = await StartAsync();
		try
		{
			// Before: the loose session is the last top-level row, after the supervisor's open worker list.
			await AssertOrderAsync(process, "Initial tree", Main, WorkerA, WorkerB, Tail, Loose);

			Move(_loose, _supervisor);

			// After: it is the third worker (registration order: after A and B), above Tail, and no longer the last top-level row.
			await AssertOrderAsync(process, "After moving the loose session under the supervisor", Main, WorkerA, WorkerB, Loose, Tail);

			var log = _app.ReadLog();
			Assert.DoesNotContain("[ERR]", log);
			Assert.DoesNotContain("[FTL]", log);
		}
		finally
		{
			_app.Stop(process);
		}
	}

	[Fact]
	public async Task A_worker_moved_to_the_top_level_becomes_a_top_level_row()
	{
		using var process = await StartAsync();
		try
		{
			await AssertOrderAsync(process, "Initial tree", Main, WorkerA, WorkerB, Tail, Loose);

			Move(_workerA, under: null);

			// After: Worker B is the only worker row; Worker A takes its place among the top-level sessions (registration order: before Tail).
			await AssertOrderAsync(process, "After moving the worker to the top level", Main, WorkerB, WorkerA, Tail, Loose);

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
