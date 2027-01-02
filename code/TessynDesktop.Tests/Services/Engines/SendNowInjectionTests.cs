using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Turns;
using TessynDesktop.Services;
using TessynDesktop.Tests.ApiModels.Routing;
using TessynDesktop.Tests.Codex.Engine;
using TessynDesktop.Tests.Services.Turns;

namespace TessynDesktop.Tests.Services.Engines;

/// <summary>
/// TC.ST.01.8 (FR.12.40 Send now), the engine side: a message written into the running turn of a live Persistent Session Process. The real
/// streaming manager and launcher over the fake <c>claude</c> in its injection modes, mostly under a real <see cref="TurnEngine"/>.
/// </summary>
/// <remarks>Created by Claude</remarks>
[Collection(TessynDesktop.Tests.Support.ProcessSpawnCollection.Name)]
public sealed class SendNowInjectionTests : IDisposable
{
	private readonly RecordingProgressSink _progress = new();
	private readonly TurnEngineHarness _h;
	private readonly FakeClaudeCli _cli = new();
	private readonly ClaudeStreamingSessionManager _manager;
	private readonly ClaudeSessionEngine _claude;
	private readonly TurnEngine _engine;
	private readonly SessionNodeModel _node = TurnEngineHarness.Node(streaming: true);

	public SendNowInjectionTests()
	{
		_h = new TurnEngineHarness(sinks: [_progress]);
		_h.Settings.Settings.ClaudePath = _cli.ClaudePath;
		_node.WorkingDirectory = _cli.Dir;

		_manager = new ClaudeStreamingSessionManager(new ClaudeProcessLauncher(_h.Settings));
		_claude  = new ClaudeSessionEngine(_h.Process, _manager, _h.Files, _h.Settings, _h.Status, new Lazy<IAgentMcpServer>(() => _h.Mcp));
		_engine  = new TurnEngine(_h.Files, _h.Registry, _h.Turns,
			TestEngines.Claude(_manager, _h.Process, _h.Files, _h.Settings, _h.Status, new Lazy<IAgentMcpServer>(() => _h.Mcp)),
			_h.Settings, new Lazy<ITelegramBridgeService>(() => _h.Telegram), _h.Attention.Service, _h.Tags.Service, [_progress]);
	}

	public void Dispose()
	{
		_manager.TerminateAll();
		_h.Dispose();
		_cli.Dispose();
	}

	private Task<TurnOutcome> Run(string message = "Hi", CancellationToken ct = default) =>
		_engine.RunAsync(new TurnRequest(_node, message, TurnEngineHarness.Chosen(profileDir: null)), null, ct);

	private Task<bool> Inject(string text) => _claude.TryInjectAsync(_node, text);

	private string[] Entries(string role) => _h.Files.Entries.Where(e => e.Role == role).Select(e => e.Content).ToArray();

	private bool Said(string text) => Entries(Constants.SessionFile.RoleAssistant).Contains(text);

	private static (string? Uuid, string Text) Line(string line)
	{
		using var doc = JsonDocument.Parse(line);
		var root = doc.RootElement;
		return (root.TryGetProperty("uuid", out var uuid) ? uuid.GetString() : null,
			root.GetProperty("message").GetProperty("content")[0].GetProperty("text").GetString()!);
	}

	private void StartProcess(List<ClaudeStreamEvent> events) =>
		_manager.EnsureStarted(_node.NodeId,
			new StreamingSpawnParams(_cli.Dir, _cli.ClaudePath, null, null, null, null, null, ModelRoute.Anthropic, false, false),
			evt => { lock (events) events.Add(evt); });

	private static bool Has(List<ClaudeStreamEvent> events, string content)
	{
		lock (events)
			return events.Any(e => e.Content == content);
	}

	[Fact]
	public async Task SendNow_StreamingTurnDuringToolCall_InjectsIntoLiveProcess_TurnNotStopped()
	{
		_cli.TurnMode = "absorb:1";
		var run = Run();
		await Waits.Until(() => Said("working"));
		var pid = _manager.GetProcessIdentity(_node.NodeId)!.Pid;

		Assert.True(await Inject("BANANA").Within());
		var outcome = await run.Within();

		Assert.False(outcome.Cancelled);
		Assert.Null(outcome.ErrorText);
		Assert.Equal(pid, _manager.GetProcessIdentity(_node.NodeId)!.Pid);
		var lines = _cli.StdinLines().Select(Line).ToArray();
		Assert.Equal(2, lines.Length);
		Assert.Equal("BANANA", lines[1].Text);
		Assert.All(lines, l => Assert.True(Guid.TryParse(l.Uuid, out _)));
		Assert.NotEqual(lines[0].Uuid, lines[1].Uuid);
		Assert.Single(_h.Files.Completions);
		// The echoes of both lines add nothing: the engine writes one USER entry (the turn's own) and the answer once.
		Assert.Equal(["Hi"], Entries(Constants.SessionFile.RoleUser));
		Assert.Equal(["working", "saw: BANANA"], Entries(Constants.SessionFile.RoleAssistant));
		Assert.Empty(Entries(Constants.SessionFile.RoleSystem));
	}

	[Fact]
	public async Task SendNow_StreamingTurnDuringFinalAnswer_FollowOnResult_CountedAsSameTurn()
	{
		_cli.TurnMode = "followon";
		var run = Run();
		await Waits.Until(() => Said("first answer"));

		Assert.True(await Inject("BANANA").Within());
		// The follow-on turn's text comes after the first result, so that result has been processed by now.
		await Waits.Until(() => Said("following on"));

		Assert.False(run.IsCompleted);
		Assert.True(_manager.IsTurnPending(_node.NodeId));
		Assert.Empty(_h.Files.Completions);
		// Still routed to the running turn: a background run reports no progress.
		Assert.Contains(_progress.Items.OfType<TurnDeltaProgress>(), d => d.Text == "following on");

		_cli.Release();
		var outcome = await run.Within();

		Assert.Null(outcome.ErrorText);
		Assert.Single(_h.Files.Completions);
		Assert.Equal(["first answer", "following on", "saw: BANANA"], Entries(Constants.SessionFile.RoleAssistant));
		Assert.Contains(_progress.Items.OfType<TurnDeltaProgress>(), d => d.Text == "saw: BANANA");
		// Tokens of both CLI results are summed; total_cost_usd is cumulative for the process (0.11, then 0.15): the turn's cost is the difference across both results, 0.15 on a new process (ISSUE.019).
		var usage = Assert.Single(_progress.Items.OfType<TurnUsageProgress>());
		Assert.Equal((16, 29, 0.15), (usage.InputTokens, usage.OutputTokens, usage.CostUsd));
	}

	[Theory]
	[InlineData("absorb:1", "working")]
	[InlineData("followon", "first answer")]
	public async Task SendNow_DoesNotOrphanThePendingTurn(string mode, string firstText)
	{
		_cli.TurnMode = mode;
		var events = new List<ClaudeStreamEvent>();
		var observed = new List<ClaudeStreamEvent>();
		StartProcess(events);
		var turn = _manager.SendTurnAsync(_node.NodeId, "Hi", CancellationToken.None, evt => { lock (observed) observed.Add(evt); });
		await Waits.Until(() => Has(events, firstText));

		Assert.True(await _manager.InjectAsync(_node.NodeId, "BANANA").Within());
		_cli.Release();
		await turn.Within();

		lock (observed)
		{
			Assert.Single(observed, e => e.Type == Constants.Turns.EventTypes.Result);
			Assert.Contains(observed, e => e.Content == "saw: BANANA");
		}
		Assert.False(_manager.IsTurnPending(_node.NodeId));
	}

	[Fact]
	public async Task SendNow_NextQueuedPromptNotWrittenBeforeOutstandingInjectionResolved()
	{
		_cli.TurnMode = "followon";
		var first = Run("First");
		await Waits.Until(() => Said("first answer"));
		Assert.True(await Inject("BANANA").Within());
		var second = Run("Second");
		await Waits.Until(() => Said("following on"));

		Assert.False(first.IsCompleted);
		Assert.False(second.IsCompleted);
		Assert.Equal(2, _cli.StdinLines().Count);

		_cli.Release();
		await first.Within();
		await second.Within();

		Assert.Equal(3, _cli.StdinLines().Count);
		Assert.StartsWith("Second", Line(_cli.StdinLines()[2]).Text);
		// The second prompt got its own answer and result: nothing shifted by one.
		Assert.Equal(["first answer", "following on", "saw: BANANA", "next answer"], Entries(Constants.SessionFile.RoleAssistant));
		Assert.Equal(2, _h.Files.Completions.Count);
	}

	[Fact]
	public async Task SendNow_ConcurrentWrites_AreSerialised()
	{
		const int Count = 20;
		_cli.TurnMode = $"absorb:{Count}";
		var events = new List<ClaudeStreamEvent>();
		StartProcess(events);
		var turn = _manager.SendTurnAsync(_node.NodeId, "Hi", CancellationToken.None);
		await Waits.Until(() => Has(events, "working"));

		// Lines far larger than the writer's buffer, so unserialised writes would interleave or throw.
		var texts = Enumerable.Range(0, Count).Select(i => $"m{i:00}-" + new string((char)('a' + i), 30_000)).ToArray();
		var results = await Task.WhenAll(texts.Select(t => Task.Run(() => _manager.InjectAsync(_node.NodeId, t)))).Within();
		await turn.Within();

		Assert.All(results, Assert.True);
		var lines = _cli.StdinLines().Skip(1).Select(Line).ToArray();
		Assert.Equal(texts.OrderBy(t => t, StringComparer.Ordinal), lines.Select(l => l.Text).OrderBy(t => t, StringComparer.Ordinal));
		Assert.Equal(Count, lines.Select(l => l.Uuid).Distinct().Count());
		lock (events)
			Assert.Single(events, e => e.Type == Constants.Turns.EventTypes.Result);
	}

	/// <summary>The engine half of the one-shot / Codex case: injection is refused, so the queue stops the turn and runs the message (FR.12.40).</summary>
	[Fact]
	public async Task SendNow_OneShotOrCodexTurn_TryInjectReturnsFalse()
	{
		// No live process (a one-shot turn, or none at all).
		Assert.False(await Inject("BANANA").Within());

		// A live process with no turn pending.
		_cli.TurnMode = "absorb:0";
		await Run().Within();
		Assert.True(_manager.IsAlive(_node.NodeId));
		Assert.False(await Inject("BANANA").Within());
		Assert.Single(_cli.StdinLines());

		await using var codex = new CodexPipelineHarness();
		Assert.False(await codex.Codex.TryInjectAsync(codex.CodexNode(), "BANANA").Within());
	}

	[Fact]
	public async Task SendNow_InjectionNeverEchoed_TurnEndsWithTheWithheldResult_AndReportsIt()
	{
		var manager = new ClaudeStreamingSessionManager(new ClaudeProcessLauncher(_h.Settings), TimeSpan.FromSeconds(1));
		var claude  = new ClaudeSessionEngine(_h.Process, manager, _h.Files, _h.Settings, _h.Status, new Lazy<IAgentMcpServer>(() => _h.Mcp));
		var engine  = new TurnEngine(_h.Files, _h.Registry, _h.Turns,
			TestEngines.Claude(manager, _h.Process, _h.Files, _h.Settings, _h.Status, new Lazy<IAgentMcpServer>(() => _h.Mcp)),
			_h.Settings, new Lazy<ITelegramBridgeService>(() => _h.Telegram), _h.Attention.Service, _h.Tags.Service, [_progress]);
		try
		{
			_cli.TurnMode = "swallow";
			var run = engine.RunAsync(new TurnRequest(_node, "Hi", TurnEngineHarness.Chosen(profileDir: null)), null, CancellationToken.None);
			await Waits.Until(() => Said("first answer"));

			var reports = new List<string>();
			Assert.True(await claude.TryInjectAsync(_node, "BANANA\nsecond line",
				new InjectionCallbacks(() => reports.Add("confirmed"), () => reports.Add(manager.IsTurnPending(_node.NodeId) ? "unconfirmed" : "too late"))).Within());
			var outcome = await run.Within();

			Assert.False(outcome.Cancelled);
			Assert.Null(outcome.ErrorText);
			Assert.Equal(["unconfirmed"], reports); // before the turn ended, so the message is first in the queue when the next turn starts
			Assert.Single(_h.Files.Completions);
			var usage = Assert.Single(_progress.Items.OfType<TurnUsageProgress>());
			Assert.Equal((11, 22, 0.11), (usage.InputTokens, usage.OutputTokens, usage.CostUsd));
			Assert.False(manager.IsTurnPending(_node.NodeId));
			Assert.True(manager.IsAlive(_node.NodeId));
		}
		finally
		{
			manager.TerminateAll();
		}
	}

	[Fact]
	public async Task StreamingProcess_StartedWithReplayUserMessages()
	{
		StartProcess([]);
		var runs = await _cli.WaitForRunsAsync(1);

		Assert.Contains("--replay-user-messages", runs[0].Record.Args);
	}

	[Fact]
	public async Task A_stop_while_an_injection_is_outstanding_kills_the_process_and_ends_the_turn_as_stopped()
	{
		_cli.TurnMode = "followon";
		using var cts = new CancellationTokenSource();
		var run = Run(ct: cts.Token);
		await Waits.Until(() => Said("first answer"));
		Assert.True(await Inject("BANANA").Within());
		await Waits.Until(() => Said("following on"));

		// As TurnRpcModule stops a turn: the token, then the process (FR.19.5).
		cts.Cancel();
		_claude.Stop(_node.NodeId);
		var outcome = await run.Within();

		Assert.True(outcome.Cancelled);
		await Waits.Until(() => !_manager.IsAlive(_node.NodeId));
		Assert.Equal(Constants.Turns.InterruptedByUserText, Entries(Constants.SessionFile.RoleSystem).Last());
		Assert.False(await Inject("late").Within());
		Assert.Equal(1, _h.Turns.GetTurnLock(_node.NodeId).CurrentCount);
	}

	[Fact]
	public async Task A_process_that_dies_while_an_injection_is_outstanding_fails_the_turn_instead_of_hanging()
	{
		_cli.TurnMode = "followon";
		var events = new List<ClaudeStreamEvent>();
		StartProcess(events);
		var turn = _manager.SendTurnAsync(_node.NodeId, "Hi", CancellationToken.None);
		await Waits.Until(() => Has(events, "first answer"));
		var reports = new List<string>();
		Assert.True(await _manager.InjectAsync(_node.NodeId, "BANANA", new InjectionCallbacks(() => Add("confirmed"), () => Add("unconfirmed"))).Within());

		_manager.Stop(_node.NodeId);

		await Assert.ThrowsAsync<InvalidOperationException>(() => turn.Within());
		lock (reports)
			Assert.Single(reports); // one of the two, whichever came first: never none, never both

		void Add(string report)
		{
			lock (reports)
				reports.Add(report);
		}
	}

	[Fact]
	public async Task The_echo_confirms_the_message_once()
	{
		_cli.TurnMode = "absorb:1";
		var run = Run();
		await Waits.Until(() => Said("working"));
		var confirmed = 0;
		var unconfirmed = 0;

		Assert.True(await _claude.TryInjectAsync(_node, "BANANA", new InjectionCallbacks(() => confirmed++, () => unconfirmed++)).Within());
		await run.Within();

		Assert.Equal((1, 0), (confirmed, unconfirmed));
	}

	[Fact]
	public async Task An_error_of_a_withheld_result_is_written_to_the_transcript_and_the_turn_goes_on()
	{
		_cli.TurnMode = "followon-error";
		var run = Run();
		await Waits.Until(() => Said("first answer"));
		Assert.True(await Inject("BANANA").Within());
		await Waits.Until(() => Said("following on"));

		Assert.False(run.IsCompleted);
		Assert.Contains("first part failed", Entries(Constants.SessionFile.RoleSystem));

		_cli.Release();
		var outcome = await run.Within();

		Assert.Null(outcome.ErrorText);
		Assert.True(Said("saw: BANANA"));
	}

	[Fact]
	public void The_echo_of_a_stdin_message_yields_its_uuid_and_no_event()
	{
		const string Echo = """{"type":"user","message":{"role":"user","content":[{"type":"text","text":"a \"tool_result\""}]},"uuid":"u-1","isReplay":true}""";

		Assert.Equal("u-1", ClaudeStreamEventParser.TryParseReplayedUuid(Echo));
		Assert.Empty(ClaudeStreamEventParser.ParseEvents(Echo));
		Assert.Null(ClaudeStreamEventParser.TryParseReplayedUuid("""{"type":"user","message":{"content":[{"type":"text","text":"isReplay"}]},"uuid":"u-2"}"""));
	}
}
