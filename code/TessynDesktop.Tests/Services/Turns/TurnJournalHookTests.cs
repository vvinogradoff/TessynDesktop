using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Turns;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Engines;
using Xunit;

namespace TessynDesktop.Tests.Services.Turns;

/// <summary>TC.RCV.02 to TC.RCV.06, TC.RCV.07 (the turn side), TC.RCV.08, the redirect: both turn paths keep the one turn journal (FR.36.1).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnJournalHookTests : IDisposable
{
	private readonly TurnEngineHarness _h = new();
	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-hook-journal-" + Guid.NewGuid().ToString("N"));
	private readonly TurnJournal _journal;

	public TurnJournalHookTests() => _journal = new TurnJournal(new FakeRun(), _root);

	public void Dispose()
	{
		_h.Dispose();
		if (Directory.Exists(_root))
			Directory.Delete(_root, recursive: true);
	}

	/// <summary>Every record on disk, whatever its run.</summary>
	private IReadOnlyList<TurnJournalRecordModel> All() => _journal.LoadInterrupted("other-run");

	private TurnEngine Interactive(ITurnJournal? journal = null) => new(_h.Files, _h.Registry, _h.Turns, TestEngines.Claude(_h.Streaming, _h.Process, _h.Files, _h.Settings, _h.Status,
		new Lazy<IAgentMcpServer>(() => _h.Mcp)), _h.Settings, new Lazy<ITelegramBridgeService>(() => _h.Telegram), _h.Attention.Service, _h.Tags.Service,
		journal: journal ?? _journal);

	private SessionTurnService Headless(IClaudeStreamingSessionManager live, out TurnEngine engine)
	{
		var router   = TestEngines.Claude(live, _h.Process, _h.Files, _h.Settings, _h.Status, new Lazy<IAgentMcpServer>(() => _h.Mcp));
		var profiles = new FakeProfileServiceForTurnService();
		var turns    = new SessionTurnService(router, _h.Files, _h.Settings, profiles, new FakeRegistryForTurnService(),
			new FakeModelServiceForTurnService(), new Lazy<ITelegramBridgeService>(() => _h.Telegram), _h.Attention.Service, _h.Tags.Service,
			new ProfileLabelService(profiles, _h.Settings), journal: _journal);
		engine = new TurnEngine(_h.Files, _h.Registry, turns, router, _h.Settings, new Lazy<ITelegramBridgeService>(() => _h.Telegram),
			_h.Attention.Service, _h.Tags.Service, journal: _journal);
		return turns;
	}

	private static ClaudeStreamEvent Init(string id) => new() { Type = "system", Subtype = "init", SessionId = id };

	[Fact]
	public async Task An_interactive_turn_has_a_running_record_with_the_init_id_while_it_runs_and_none_after_it_ends()
	{
		IReadOnlyList<TurnJournalRecordModel>? during = null;
		_h.Process.Script((_, onEvent, _) =>
		{
			onEvent(Init("init-id"));
			during = All();
			onEvent(Evt.Assistant("ok"));
			onEvent(Evt.Result("init-id"));
			return Task.CompletedTask;
		});

		await Interactive().RunAsync(new TurnRequest(TurnEngineHarness.Node(), "Hi", TurnEngineHarness.Chosen(model: "opus", effort: "high"))).Within();

		var record = Assert.Single(during!);
		Assert.Equal(TurnJournalState.Running, record.State);
		Assert.Equal(TurnJournalPath.Interactive, record.Path);
		Assert.Equal(TurnSource.User, record.TurnSource);
		Assert.Equal(TurnJournalKind.User, record.Origin.Kind);
		Assert.Equal("Hi", record.Prompt);
		Assert.Equal("opus", record.ModelId);
		Assert.Equal("high", record.Effort);
		Assert.Equal(TurnEngineHarness.NodeId, record.NodeId);
		Assert.Equal("init-id", record.ConversationId);
		Assert.Empty(All());
	}

	[Fact]
	public async Task An_error_result_and_a_cancel_each_remove_the_record()
	{
		_h.Process.ScriptEvents(Evt.ResultError("boom"));
		await Interactive().RunAsync(new TurnRequest(TurnEngineHarness.Node(), "Hi", TurnEngineHarness.Chosen())).Within();
		Assert.Empty(All());

		using var cts = new CancellationTokenSource();
		_h.Process.OnLaunch = _ => cts.Cancel();
		_h.Process.Script(async (_, _, ct) => await Task.Delay(Timeout.Infinite, ct));
		await Interactive().RunAsync(new TurnRequest(TurnEngineHarness.Node(), "Hi", TurnEngineHarness.Chosen()), null, cts.Token).Within();
		Assert.Empty(All());
	}

	[Fact]
	public async Task A_send_queued_behind_a_running_turn_has_a_queued_record_that_becomes_running_and_then_goes()
	{
		var turnLock = _h.Turns.GetTurnLock(TurnEngineHarness.NodeId);
		await turnLock.WaitAsync();
		_h.Process.ScriptEvents(Evt.Assistant("ok"), Evt.Result("s1"));

		var run = Interactive().RunAsync(new TurnRequest(TurnEngineHarness.Node(), "waiting", TurnEngineHarness.Chosen()));
		await Waits.Until(() => All().Count == 1);

		Assert.Equal(TurnJournalState.Queued, All()[0].State);
		Assert.False(_journal.TryGetRunning(TurnEngineHarness.NodeId, out _));

		turnLock.Release();
		await run.Within();
		Assert.Empty(All());
	}

	[Fact]
	public async Task A_send_stopped_while_queued_leaves_no_record()
	{
		var turnLock = _h.Turns.GetTurnLock(TurnEngineHarness.NodeId);
		await turnLock.WaitAsync();
		using var cts = new CancellationTokenSource();

		var run = Interactive().RunAsync(new TurnRequest(TurnEngineHarness.Node(), "waiting", TurnEngineHarness.Chosen()), null, cts.Token);
		await Waits.Until(() => All().Count == 1);
		cts.Cancel();
		await run.Within();

		Assert.Empty(All());
		turnLock.Release();
	}

	[Fact]
	public async Task A_headless_turn_journals_its_origin_attempt_and_resumes_the_conversation_of_the_record()
	{
		var turns = Headless(_h.Streaming, out _);
		var node  = TurnEngineHarness.Node(); // no ClaudeSessionId: a first-turn death left none on the node
		var origin = new TurnOriginModel { Kind = TurnJournalKind.WorkerSendAsync, SupervisorNodeId = "sup", WorkerName = "w1", Detail = "brief", ResumeAttempt = 1, ResumeConversationId = "init-id" };
		IReadOnlyList<TurnJournalRecordModel>? during = null;
		string? resumedId = "unset";
		_h.Process.OnLaunch = call =>
		{
			during    = All();
			resumedId = call.SessionId;
		};
		_h.Process.ScriptEvents(Evt.Assistant("ok"), Evt.Result("init-id"));

		var result = await turns.RunTurnAsync(node, "[Resumed] continue", TurnSource.Resumed, new TurnOptionsModel(ModelId: "claude-opus-5-5"), default, origin).Within();

		Assert.False(result.IsError, result.ErrorMessage);
		var record = Assert.Single(during!);
		Assert.Equal(TurnJournalPath.Headless, record.Path);
		Assert.Equal(TurnSource.Resumed, record.TurnSource);
		Assert.Equal(1, record.ResumeAttempt);
		Assert.Equal("init-id", record.ConversationId);
		Assert.Equal("sup", record.Origin.SupervisorNodeId);
		Assert.Equal("w1", record.Origin.WorkerName);
		Assert.Equal("brief", record.Origin.Detail);
		Assert.Equal("claude-opus-5-5", record.ModelId);
		Assert.Equal("init-id", resumedId);
		Assert.Equal(EntrySources.Resumed, _h.Files.Entries.Last(e => e.Role == Constants.SessionFile.RoleUser).Source);
		Assert.Empty(All());
	}

	[Fact]
	public async Task A_headless_turn_without_an_origin_is_a_user_or_schedule_record_by_its_source()
	{
		var turns = Headless(_h.Streaming, out _);
		var kinds = new List<TurnJournalKind>();
		_h.Process.OnLaunch = _ => kinds.Add(All().Single().Origin.Kind);
		_h.Process.ScriptEvents(Evt.Result("s1"));
		_h.Process.ScriptEvents(Evt.Result("s1"));

		await turns.RunTurnAsync(TurnEngineHarness.Node(), "a", TurnSource.Web).Within();
		await turns.RunTurnAsync(TurnEngineHarness.Node("s1"), "b", TurnSource.Scheduled).Within();

		Assert.Equal([TurnJournalKind.User, TurnJournalKind.Schedule], kinds);
	}

	[Fact]
	public async Task The_orderly_stop_keeps_the_record_of_a_turn_that_ends_by_the_kill()
	{
		_h.Process.Script(async (_, _, ct) =>
		{
			_journal.MarkAllStoppedByRestart(); // what OrderlyStop does before it kills the processes
			await Task.Delay(Timeout.Infinite, ct);
		});
		using var cts = new CancellationTokenSource();
		_h.Process.OnLaunch = _ => cts.CancelAfter(50); // the kill ends the turn through its normal path

		await Interactive().RunAsync(new TurnRequest(TurnEngineHarness.Node(), "Hi", TurnEngineHarness.Chosen()), null, cts.Token).Within();

		var kept = Assert.Single(All());
		Assert.Equal("restart", kept.StoppedBy);
	}

	[Fact]
	public async Task A_headless_turn_redirected_into_the_live_process_stays_one_record_with_the_session_model_and_the_redirect_path()
	{
		var live  = new LiveProcessStreamingManager();
		var turns = Headless(live, out var engine);
		var node  = TurnEngineHarness.Node(streaming: true);
		node.ModelId = "claude-sonnet-5-5";
		live.ScriptTurn(Evt.Assistant("first"), Evt.Result("s1"));
		await engine.RunAsync(new TurnRequest(node, "Hi", TurnEngineHarness.Chosen(model: "claude-sonnet-5-5"))).Within();

		IReadOnlyList<TurnJournalRecordModel>? during = null;
		live.ScriptTurn(Evt.Assistant("headless"), Evt.Result("s1"));
		live.OnSend = () => during = All();
		await turns.RunTurnAsync(node, "do it", TurnSource.Scheduled, new TurnOptionsModel(ModelId: "claude-opus-5-5")).Within();

		var record = Assert.Single(during!);
		Assert.Equal(TurnJournalPath.StreamingRedirect, record.Path);
		Assert.Equal("claude-sonnet-5-5", record.ModelId);
		Assert.Empty(All());
	}

	[Fact]
	public async Task When_the_windows_session_ends_a_turn_that_then_ends_by_an_error_keeps_its_record()
	{
		var signal = new FakeSessionEnd();
		using var freeze = new JournalFreezeOnSessionEnd(signal, _journal);
		_h.Process.Script((_, onEvent, _) =>
		{
			signal.Query(); // the session is ending; the claude child dies next, and its turn ends through the error path
			onEvent(Evt.ResultError("process killed"));
			return Task.CompletedTask;
		});

		await Interactive().RunAsync(new TurnRequest(TurnEngineHarness.Node(), "Hi", TurnEngineHarness.Chosen())).Within();

		Assert.Equal("restart", Assert.Single(All()).StoppedBy);
	}

	[Fact]
	public async Task A_disposed_freeze_no_longer_listens()
	{
		var signal = new FakeSessionEnd();
		new JournalFreezeOnSessionEnd(signal, _journal).Dispose();
		_h.Process.Script((_, onEvent, _) =>
		{
			signal.Query();
			onEvent(Evt.ResultError("boom"));
			return Task.CompletedTask;
		});

		await Interactive().RunAsync(new TurnRequest(TurnEngineHarness.Node(), "Hi", TurnEngineHarness.Chosen())).Within();

		Assert.Empty(All());
	}

	private sealed class FakeSessionEnd : ISessionEndSignal
	{
		public event Action? QueryEndSession;
		public event Action? EndSessionCancelled;
		public event Action? SessionEnded;
		public void Query() => QueryEndSession?.Invoke();
		public void Cancel() => EndSessionCancelled?.Invoke();
		public void End() => SessionEnded?.Invoke();
	}

	private sealed class FakeRun : IDaemonRunInfo
	{
		public string RunId => "run-now";
		public int ProcessId => 1;
	}
}
