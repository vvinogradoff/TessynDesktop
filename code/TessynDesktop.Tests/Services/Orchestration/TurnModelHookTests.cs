using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Turns;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Engines;
using TessynDesktop.Tests.Services.Turns;
using Xunit;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>TC.DOM.16 and TC.DOM.17 (FR.16.10): both turn paths record the turn's model at the start and clear it at the end.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnModelHookTests : IDisposable
{
	private readonly TurnEngineHarness _h = new();
	private readonly RecordingTurnModels _models = new();

	public void Dispose() => _h.Dispose();

	private TurnEngine InteractiveEngine() => new(_h.Files, _h.Registry, _h.Turns, TestEngines.Claude(_h.Streaming, _h.Process, _h.Files, _h.Settings, _h.Status,
		new Lazy<IAgentMcpServer>(() => _h.Mcp)), _h.Settings, new Lazy<ITelegramBridgeService>(() => _h.Telegram), _h.Attention.Service, _h.Tags.Service,
		journal: _models.Journal);

	[Fact]
	public async Task The_interactive_path_records_the_resolved_model_while_the_turn_runs_and_clears_it_after()
	{
		string? seen = "unset";
		var running  = false;
		_h.Process.OnLaunch = _ => running = _models.Registry.TryGetRunning(TurnEngineHarness.NodeId, out seen);
		_h.Process.ScriptEvents(Evt.Assistant("ok"), Evt.Result("s1"));

		await InteractiveEngine().RunAsync(new TurnRequest(TurnEngineHarness.Node(), "Hi", TurnEngineHarness.Chosen(model: "api:kimi-k3"))).Within();

		Assert.True(running);
		Assert.Equal("api:kimi-k3", seen);
		Assert.False(_models.Registry.TryGetRunning(TurnEngineHarness.NodeId, out _));
		Assert.Equal(["api:kimi-k3"], _models.Tracked);
	}

	[Fact]
	public async Task The_interactive_path_clears_the_model_after_a_cancel()
	{
		using var cts = new System.Threading.CancellationTokenSource();
		_h.Process.OnLaunch = _ => cts.Cancel();
		_h.Process.Script(async (_, _, ct) => await Task.Delay(System.Threading.Timeout.Infinite, ct));

		await InteractiveEngine().RunAsync(new TurnRequest(TurnEngineHarness.Node(), "Hi", TurnEngineHarness.Chosen()), null, cts.Token).Within();

		Assert.False(_models.Registry.TryGetRunning(TurnEngineHarness.NodeId, out _));
		Assert.Single(_models.Tracked);
	}

	[Fact]
	public async Task The_headless_path_records_the_turns_model_and_clears_it_in_the_finally()
	{
		var turns = Headless(_h.Streaming, out _);
		var node  = TurnEngineHarness.Node();
		node.ModelId = "claude-sonnet-5-5";

		string? seen = "unset";
		_h.Process.OnLaunch = _ => _models.Registry.TryGetRunning(node.NodeId, out seen);
		_h.Process.ScriptEvents(Evt.Assistant("ok"), Evt.Result("s1"));

		var result = await turns.RunTurnAsync(node, "go", TurnSource.Scheduled, new TurnOptionsModel { ModelId = "claude-opus-5-5" }).Within();

		Assert.False(result.IsError, result.ErrorMessage);
		Assert.Equal("claude-opus-5-5", seen); // the schedule's pick, not the stored model
		Assert.False(_models.Registry.TryGetRunning(node.NodeId, out _));
		Assert.Equal(["claude-opus-5-5"], _models.Tracked);
	}

	[Fact]
	public async Task A_headless_turn_redirected_into_the_streaming_process_is_governed_by_the_session_model_and_leaves_no_entry()
	{
		var live  = new LiveProcessStreamingManager();
		var turns = Headless(live, out var engine);
		var node  = TurnEngineHarness.Node(streaming: true);
		node.ModelId = "claude-sonnet-5-5";

		live.ScriptTurn(Evt.Assistant("first"), Evt.Result("s1"));
		await engine.RunAsync(new TurnRequest(node, "Hi", TurnEngineHarness.Chosen(model: "claude-sonnet-5-5"))).Within();
		Assert.False(_models.Registry.TryGetRunning(node.NodeId, out _));

		live.ScriptTurn(Evt.Assistant("headless"), Evt.Result("s1"));
		await turns.RunTurnAsync(node, "do it", TurnSource.Scheduled, new TurnOptionsModel { ModelId = "claude-opus-5-5" }).Within();

		// Interactive turn, then the headless pick, then the redirect (the live process ignores the pick: the session's model governs).
		Assert.Equal(["claude-sonnet-5-5", "claude-opus-5-5", "claude-sonnet-5-5"], _models.Tracked);
		Assert.False(_models.Registry.TryGetRunning(node.NodeId, out _));
	}

	private SessionTurnService Headless(IClaudeStreamingSessionManager live, out TurnEngine engine)
	{
		var router   = TestEngines.Claude(live, _h.Process, _h.Files, _h.Settings, _h.Status, new Lazy<IAgentMcpServer>(() => _h.Mcp));
		var profiles = new FakeProfileServiceForTurnService();
		var turns    = new SessionTurnService(router, _h.Files, _h.Settings, profiles, new FakeRegistryForTurnService(),
			new FakeModelServiceForTurnService(), new Lazy<ITelegramBridgeService>(() => _h.Telegram), _h.Attention.Service, _h.Tags.Service,
			new ProfileLabelService(profiles, _h.Settings), journal: _models.Journal);
		engine = new TurnEngine(_h.Files, _h.Registry, turns, router, _h.Settings, new Lazy<ITelegramBridgeService>(() => _h.Telegram),
			_h.Attention.Service, _h.Tags.Service, journal: _models.Journal);
		return turns;
	}

	/// <summary>The real registry over a journal that remembers the model of every record it begins and every redirect.</summary>
	private sealed class RecordingTurnModels
	{
		private readonly JournalTurnModels _inner;

		public RecordingTurnModels() => _inner = new JournalTurnModels(new RecordingJournal(this, new JournalTurnModels().Journal));

		public ITurnModelRegistry Registry => _inner;
		public ITurnJournal Journal => _inner.Journal;
		public List<string?> Tracked { get; } = [];
	}

	private sealed class RecordingJournal : ITurnJournal
	{
		private readonly RecordingTurnModels _owner;
		private readonly ITurnJournal _inner;

		public RecordingJournal(RecordingTurnModels owner, ITurnJournal inner)
		{
			_owner = owner;
			_inner = inner;
		}

		public ITurnJournalEntry Begin(TurnJournalRecordModel record)
		{
			_owner.Tracked.Add(record.ModelId);
			return new RecordingEntry(_owner, _inner.Begin(record));
		}

		public bool TryGetRunning(string nodeId, out string? modelId) => _inner.TryGetRunning(nodeId, out modelId);
		public void MarkAllStoppedByRestart() => _inner.MarkAllStoppedByRestart();
		public void FreezeForSessionEnd() => _inner.FreezeForSessionEnd();
		public void UnfreezeAfterCancelledSessionEnd() => _inner.UnfreezeAfterCancelledSessionEnd();
		public void SetConversationIdOfRunningTurn(string nodeId, string conversationId) => _inner.SetConversationIdOfRunningTurn(nodeId, conversationId);
		public IReadOnlyList<TurnJournalRecordModel> LoadInterrupted(string currentRunId) => _inner.LoadInterrupted(currentRunId);
		public void Remove(string turnId) => _inner.Remove(turnId);
	}

	private sealed class RecordingEntry : ITurnJournalEntry
	{
		private readonly RecordingTurnModels _owner;
		private readonly ITurnJournalEntry _inner;

		public RecordingEntry(RecordingTurnModels owner, ITurnJournalEntry inner)
		{
			_owner = owner;
			_inner = inner;
		}

		public string TurnId => _inner.TurnId;
		public void SetConversationId(string conversationId) => _inner.SetConversationId(conversationId);
		public void AddProcess(int pid, DateTime startTimeUtc, ProcessKind kind) => _inner.AddProcess(pid, startTimeUtc, kind);
		public void SetBackgroundTasks(IReadOnlyList<TurnJournalBackgroundTaskModel> tasks) => _inner.SetBackgroundTasks(tasks);
		public void SetProfileId(string? profileId) => _inner.SetProfileId(profileId);

		public void Redirect(string? modelId, TurnJournalPath path)
		{
			_owner.Tracked.Add(modelId);
			_inner.Redirect(modelId, path);
		}

		public void MarkRunning() => _inner.MarkRunning();
		public void Complete(bool endedCleanly = false) => _inner.Complete(endedCleanly);
		public void Dispose() => _inner.Dispose();
	}
}
