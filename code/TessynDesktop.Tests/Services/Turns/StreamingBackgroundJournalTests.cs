using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Turns;
using TessynDesktop.Services;
using TessynDesktop.Tests.Codex.Fakes;
using Xunit;

namespace TessynDesktop.Tests.Services.Turns;

/// <summary>
/// FR.36.6 and S4 over a scripted live streaming process: TC.RCV.40 (a resumed turn starts a persistent process), TC.RCV.41 (the idle backgroundTasks record),
/// TC.RCV.42 (a background-task turn), the streaming part of TC.RCV.04 and the live process on every journaled turn.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class StreamingBackgroundJournalTests : IDisposable
{
	private const int Pid = 4242;

	private readonly TurnEngineHarness _h = new();
	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-stream-journal-" + Guid.NewGuid().ToString("N"));
	private readonly ManualTimerTimeProvider _clock = new();
	private readonly TurnJournal _journal;
	private readonly BackgroundStreamingManager _live = new();
	private readonly SessionEngineRegistry _router;
	private readonly DateTime _processStart = new(2026, 12, 4, 8, 0, 0, DateTimeKind.Utc);

	public StreamingBackgroundJournalTests()
	{
		_journal = new TurnJournal(new FakeRun(), _root, _clock);
		_live.Identity = new StreamingProcessIdentity(Pid, _processStart);
		_router = new SessionEngineRegistry([new ClaudeSessionEngine(_h.Process, _live, _h.Files, _h.Settings, _h.Status, new Lazy<IAgentMcpServer>(() => _h.Mcp),
			journal: _journal)]);
	}

	public void Dispose()
	{
		_h.Dispose();
		if (Directory.Exists(_root))
			Directory.Delete(_root, recursive: true);
	}

	private IReadOnlyList<TurnJournalRecordModel> All() => _journal.LoadInterrupted("other-run");

	private TurnEngine Interactive() => new(_h.Files, _h.Registry, _h.Turns, _router, _h.Settings, new Lazy<ITelegramBridgeService>(() => _h.Telegram),
		_h.Attention.Service, _h.Tags.Service, journal: _journal);

	private SessionTurnService Headless()
	{
		var profiles = new FakeProfileServiceForTurnService();
		return new SessionTurnService(_router, _h.Files, _h.Settings, profiles, new FakeRegistryForTurnService(), new FakeModelServiceForTurnService(),
			new Lazy<ITelegramBridgeService>(() => _h.Telegram), _h.Attention.Service, _h.Tags.Service, new ProfileLabelService(profiles, _h.Settings), journal: _journal);
	}

	private static ClaudeStreamEvent Init(string id) => new() { Type = "system", Subtype = "init", SessionId = id };

	private static ClaudeStreamEvent Tasks(params (string Id, string Description)[] tasks) => new()
	{
		Type            = "system",
		Subtype         = "background_tasks_changed",
		BackgroundTasks = tasks.Select(t => new TurnJournalBackgroundTaskModel { Id = t.Id, Description = t.Description }).ToList(),
	};

	private static ClaudeStreamEvent Notification(string status, string summary) =>
		new() { Type = "system", Subtype = "task_notification", TaskId = "t1", TaskStatus = status, Content = summary };

	/// <summary>One finished interactive turn on a streaming node that leaves the given tasks running.</summary>
	private async Task<SessionNodeModel> TurnLeavingTasks(params (string Id, string Description)[] tasks)
	{
		var node = TurnEngineHarness.Node(streaming: true);
		_live.ScriptTurn(Init("s1"), Evt.Assistant("started"), Tasks(tasks), Evt.Result("s1"));
		await Interactive().RunAsync(new TurnRequest(node, "run it", TurnEngineHarness.Chosen())).Within();
		return node;
	}

	[Fact]
	public async Task An_idle_streaming_session_with_tasks_keeps_one_background_tasks_record_with_the_process()
	{
		await TurnLeavingTasks(("t1", "ping localhost"));

		var record = Assert.Single(All());
		Assert.Equal(TurnJournalKind.BackgroundTasks, record.Origin.Kind);
		Assert.Equal(TurnJournalState.Running, record.State);
		Assert.Equal("s1", record.ConversationId);
		Assert.Equal(TurnEngineHarness.NodeId, record.NodeId);
		var task = Assert.Single(record.BackgroundTasks);
		Assert.Equal(("t1", "ping localhost"), (task.Id, task.Description));
		var process = Assert.Single(record.Processes);
		Assert.Equal((Pid, _processStart, ProcessKind.ClaudeCli), (process.Pid, process.StartTimeUtc, process.ProcessKind));
		Assert.False(_journal.TryGetRunning(TurnEngineHarness.NodeId, out _), "the idle record is no running turn");
	}

	[Fact]
	public async Task The_task_list_updates_the_record_and_each_update_refreshes_the_last_update_time()
	{
		await TurnLeavingTasks(("t1", "first"));
		var before = Assert.Single(All()).UpdatedAtUtc;

		_clock.Advance(TimeSpan.FromSeconds(30));
		_live.EmitBackground(Tasks(("t1", "first"), ("t2", "second")));

		var record = Assert.Single(All());
		Assert.Equal(["t1", "t2"], record.BackgroundTasks.Select(t => t.Id));
		Assert.True(record.UpdatedAtUtc > before);
	}

	[Fact]
	public async Task An_empty_task_list_removes_the_record()
	{
		await TurnLeavingTasks(("t1", "first"));

		_live.EmitBackground(Notification("completed", "done"), Tasks());

		Assert.Empty(All());
	}

	[Fact]
	public async Task A_task_list_reported_during_a_turn_is_recorded_only_when_the_turn_ends()
	{
		var node = TurnEngineHarness.Node(streaming: true);
		IReadOnlyList<TurnJournalRecordModel>? during = null;
		_live.ScriptTurn(Init("s1"), Tasks(("t1", "first")), Evt.Assistant("ok"));
		_live.OnTurnEvents = () => during = All();
		_live.ScriptTurn(Evt.Result("s1"));

		await Interactive().RunAsync(new TurnRequest(node, "run it", TurnEngineHarness.Chosen())).Within();

		Assert.Equal(TurnJournalKind.BackgroundTasks, Assert.Single(All()).Origin.Kind);
		Assert.All(during ?? [], r => Assert.NotEqual(TurnJournalKind.BackgroundTasks, r.Origin.Kind));
	}

	[Fact]
	public async Task A_stop_a_toggle_off_or_a_normal_exit_while_the_daemon_runs_removes_the_record()
	{
		await TurnLeavingTasks(("t1", "first"));
		Assert.Single(All());

		_live.Exit(TurnEngineHarness.NodeId); // the manager raises ProcessExited for all three

		Assert.Empty(All());
	}

	[Fact]
	public async Task The_orderly_stop_keeps_the_record_even_though_it_kills_the_process()
	{
		await TurnLeavingTasks(("t1", "first"));

		_journal.MarkAllStoppedByRestart();
		_live.Exit(TurnEngineHarness.NodeId);

		var record = Assert.Single(All());
		Assert.Equal("restart", record.StoppedBy);
		Assert.Single(record.BackgroundTasks);
	}

	[Fact]
	public async Task A_new_process_discards_the_record_of_the_old_one()
	{
		var node = await TurnLeavingTasks(("t1", "first"));
		_live.Kill(); // the process is gone without the exit event (a route change replaces it silently)

		_live.ScriptTurn(Init("s1"), Evt.Assistant("again"), Evt.Result("s1"));
		await Interactive().RunAsync(new TurnRequest(node, "again", TurnEngineHarness.Chosen())).Within();

		Assert.Empty(All());
	}

	[Fact]
	public async Task A_turn_the_cli_starts_when_a_task_finishes_is_journaled_as_a_background_task_turn_and_removed_at_its_result()
	{
		await TurnLeavingTasks(("t1", "ping localhost"));

		_live.EmitBackground(Notification("completed", "ping ended"), Tasks(), Init("s1"), Evt.Assistant("The ping finished."));

		var record = Assert.Single(All());
		Assert.Equal(TurnJournalPath.BackgroundTask, record.Path);
		Assert.Equal(TurnJournalKind.User, record.Origin.Kind);
		Assert.Equal(TurnJournalState.Running, record.State);
		Assert.Equal("s1", record.ConversationId);
		Assert.Equal(Pid, Assert.Single(record.Processes).Pid);
		Assert.Contains("ping ended", record.Prompt);
		Assert.True(_journal.TryGetRunning(TurnEngineHarness.NodeId, out _));

		_live.EmitBackground(Evt.Result("s1"));

		Assert.Empty(All());
	}

	[Fact]
	public async Task A_background_task_turn_with_tasks_still_running_hands_the_record_back_at_its_result()
	{
		await TurnLeavingTasks(("t1", "first"), ("t2", "second"));

		_live.EmitBackground(Notification("completed", "first ended"), Tasks(("t2", "second")), Init("s1"));
		Assert.Equal(TurnJournalPath.BackgroundTask, Assert.Single(All()).Path);

		_live.EmitBackground(Evt.Result("s1"));

		var record = Assert.Single(All());
		Assert.Equal(TurnJournalKind.BackgroundTasks, record.Origin.Kind);
		Assert.Equal("t2", Assert.Single(record.BackgroundTasks).Id);
	}

	[Fact]
	public async Task A_later_interactive_turn_and_the_headless_redirect_record_the_live_process_too()
	{
		var node = await TurnLeavingTasks(("t1", "first"));
		IReadOnlyList<TurnJournalRecordModel>? interactive = null;
		_live.ScriptTurn(Evt.Assistant("more"), Evt.Result("s1"));
		_live.OnSend = () => interactive = All();
		await Interactive().RunAsync(new TurnRequest(node, "again", TurnEngineHarness.Chosen())).Within();

		var turn = Assert.Single(interactive!, r => r.Origin.Kind == TurnJournalKind.User);
		Assert.Equal(Pid, Assert.Single(turn.Processes).Pid);
		Assert.Equal(_processStart, turn.Processes[0].StartTimeUtc);

		IReadOnlyList<TurnJournalRecordModel>? redirect = null;
		_live.ScriptTurn(Evt.Assistant("headless"), Evt.Result("s1"));
		_live.OnSend = () => redirect = All();
		await Headless().RunTurnAsync(node, "do it", TurnSource.Scheduled).Within();

		var redirected = Assert.Single(redirect!, r => r.Path == TurnJournalPath.StreamingRedirect);
		Assert.Equal(Pid, Assert.Single(redirected.Processes).Pid);
	}

	[Fact]
	public async Task A_resumed_turn_of_a_streaming_session_without_a_process_starts_the_persistent_process_and_resumes_the_conversation()
	{
		var node   = TurnEngineHarness.Node(streaming: true);
		var origin = new TurnOriginModel { Kind = TurnJournalKind.BackgroundTasks, ResumeAttempt = 1, ResumeConversationId = "conv-9" };
		_live.Kill();
		_live.ScriptTurn(Init("conv-9"), Evt.Assistant("back"), Evt.Result("conv-9"));

		var result = await Headless().RunTurnAsync(node, "[Resumed] check", TurnSource.Resumed, new TurnOptionsModel(ModelId: "claude-opus-5-5"), default, origin).Within();

		Assert.False(result.IsError);
		var spawn = Assert.Single(_live.EnsureCalls);
		Assert.Equal("conv-9", spawn.SessionId);
		Assert.Single(_live.Sends);
		Assert.Empty(_h.Process.Calls);
		Assert.True(_live.IsAlive(node.NodeId));
		Assert.Empty(All());
	}

	[Fact]
	public async Task A_resumed_turn_of_a_non_streaming_session_and_every_other_source_keep_the_one_shot_process()
	{
		var plain = TurnEngineHarness.Node();
		_h.Process.ScriptEvents(Evt.Assistant("ok"), Evt.Result("s2"));
		await Headless().RunTurnAsync(plain, "[Resumed] go", TurnSource.Resumed, null, default,
			new TurnOriginModel { Kind = TurnJournalKind.User, ResumeAttempt = 1, ResumeConversationId = "c" }).Within();
		Assert.Single(_h.Process.Calls);
		Assert.Empty(_live.EnsureCalls);

		var streaming = TurnEngineHarness.Node(streaming: true);
		_live.Kill();
		_h.Process.ScriptEvents(Evt.Assistant("ok"), Evt.Result("s3"));
		await Headless().RunTurnAsync(streaming, "do it", TurnSource.Scheduled).Within();
		Assert.Equal(2, _h.Process.Calls.Count);
		Assert.Empty(_live.EnsureCalls);
	}

	private sealed class FakeRun : IDaemonRunInfo
	{
		public string RunId => "run-now";
		public int ProcessId => 1;
	}

	/// <summary>A streaming manager whose process can also speak by itself, as the CLI does when a background task ends.</summary>
	private sealed class BackgroundStreamingManager : IClaudeStreamingSessionManager
	{
		private readonly Queue<ClaudeStreamEvent[]> _turns = new();
		private Action<ClaudeStreamEvent>? _primary;
		private bool _alive;
		private volatile bool _pending;

		public StreamingProcessIdentity? Identity { get; set; }
		public List<StreamingSpawnParams> EnsureCalls { get; } = [];
		public List<string> Sends { get; } = [];
		public Action? OnSend { get; set; }
		public Action? OnTurnEvents { get; set; }

		public void ScriptTurn(params ClaudeStreamEvent[] events) => _turns.Enqueue(events);

		/// <summary>Output the process produces outside any turn.</summary>
		public void EmitBackground(params ClaudeStreamEvent[] events)
		{
			foreach (var evt in events)
				_primary!(evt);
		}

		public void Kill() => _alive = false;

		/// <summary>The process ended (Stop, a normal exit): the manager raises the event.</summary>
		public void Exit(string nodeId)
		{
			_alive = false;
			ProcessExited?.Invoke(nodeId);
		}

		public bool EnsureStarted(string nodeId, StreamingSpawnParams spawnParams, Action<ClaudeStreamEvent> onEvent)
		{
			_primary = onEvent;
			if (_alive)
				return false;

			_alive = true;
			EnsureCalls.Add(spawnParams);
			return true;
		}

		public Task SendTurnAsync(string nodeId, string userMessage, CancellationToken cancellationToken, Action<ClaudeStreamEvent>? onTurnEvent = null)
		{
			Sends.Add(userMessage);
			OnSend?.Invoke();
			_pending = true;
			try
			{
				while (_turns.Count > 0)
				{
					foreach (var evt in _turns.Dequeue())
					{
						_primary!(evt);
						onTurnEvent?.Invoke(evt);
						if (evt.Type == "result")
							goto done;
					}
					OnTurnEvents?.Invoke();
				}
			}
			finally
			{
				_pending = false;
			}

			done:
			_pending = false;
			return Task.CompletedTask;
		}

		public bool IsAlive(string nodeId) => _alive;
		public StreamingProcessIdentity? GetProcessIdentity(string nodeId) => _alive ? Identity : null;
		public bool IsTurnPending(string nodeId) => _pending;
		public void Stop(string nodeId) => Exit(nodeId);
		public void TerminateAll() { }
		public event Action<string>? ProcessExited;
	}
}
