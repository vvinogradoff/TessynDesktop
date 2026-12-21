using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Turns;

namespace TessynDesktop.Tests.Services.Stop;

/// <summary>One claude launch that stays "running" until the test releases it or a Stop cancels it.</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class Launch(string nodeId, string message)
{
	public string NodeId { get; } = nodeId;
	public string Message { get; } = message;
	public TaskCompletionSource<string> Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
	public bool Cancelled { get; set; }
	public bool CancelledAtStart { get; init; }
}

/// <summary>A process manager whose turns block until released (or end at once when <see cref="Blocking"/> is off).</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class GateProcessManager : IClaudeProcessManager
{
	private readonly object _gate = new();
	private readonly List<Launch> _launches = [];

	public bool Blocking { get; set; } = true;
	public Action<Launch>? OnLaunch { get; set; }
	public int ActiveProcessCount => 0;

	public IReadOnlyList<Launch> Launches
	{
		get { lock (_gate) return [.. _launches]; }
	}

	public async Task SendMessageAsync(
		string workingDirectory, string claudePath, string? sessionId, string userMessage,
		Action<ClaudeStreamEvent> onEvent, string? model = null, string? profileConfigDir = null,
		string? effort = null, string? mcpConfigPath = null, ModelRoute? route = null,
		bool disableTools = false, bool chrome = false, bool disallowNativeScheduling = false,
		LocalToolSpec? localToolSpec = null, bool strictMcpConfig = false, string? nodeId = null,
		CancellationToken cancellationToken = default)
	{
		var launch = new Launch(nodeId ?? string.Empty, userMessage) { CancelledAtStart = cancellationToken.IsCancellationRequested };
		lock (_gate)
			_launches.Add(launch);
		OnLaunch?.Invoke(launch);

		if (!Blocking)
			launch.Released.TrySetResult("done");

		try
		{
			var text = await launch.Released.Task.WaitAsync(cancellationToken);
			onEvent(Evt.Assistant(text));
			onEvent(Evt.Result("sess-" + launch.NodeId));
		}
		catch (OperationCanceledException)
		{
			launch.Cancelled = true;
			throw;
		}
	}

	public Task<string?> RunPrintModeAsync(string claudePath, string prompt, string? model = null, string? profileConfigDir = null,
		int timeoutMs = 60000, CancellationToken cancellationToken = default) => throw new NotSupportedException();

	public void TerminateAll() { }
}

/// <summary>A real event bus that also remembers what was published.</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class RecordingBus : IRemoteEventBus
{
	private readonly object _gate = new();
	private readonly List<(string Method, object Payload)> _published = [];

	public RemoteEventBus Inner { get; } = new();

	public event Action<RemoteNotification>? Published { add => Inner.Published += value; remove => Inner.Published -= value; }

	public void Publish(string method, object payload)
	{
		lock (_gate)
			_published.Add((method, payload));
		Inner.Publish(method, payload);
	}

	public void PublishCoalesced(string method, string key, Func<object?> payloadFactory, TimeSpan window) =>
		Inner.PublishCoalesced(method, key, payloadFactory, window);

	public void FlushPending(string method, string key) => Inner.FlushPending(method, key);

	public int QueueChanges(string nodeId)
	{
		lock (_gate)
			return _published.Count(p => p.Method == RemoteProtocol.Events.SessionQueueChanged && ((SessionQueueChangedPayload)p.Payload).NodeId == nodeId);
	}
}

/// <summary>
/// The Stop feature wired as the daemon wires it, over real services (settings, registry, session files, turn service, engine, attention, drafts,
/// scheduler, journal, MCP server) with only the claude processes faked.
/// </summary>
/// <remarks>Created by Claude</remarks>
internal sealed class StopTestEnv : IDisposable
{
	/// <param name="streaming">A real streaming manager for the session engine; null = <see cref="Streaming"/>, the scripted one.</param>
	public StopTestEnv(Func<AppSettingsService, IClaudeStreamingSessionManager>? streaming = null)
	{
		Dir = Path.Combine(Path.GetTempPath(), "stop-tests-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Dir);

		Settings = new AppSettingsService(Dir);
		Settings.Settings.SessionFilesRoot  = Dir;
		Settings.Settings.ClaudePath        = "claude-test";
		Settings.Settings.AgentToolsEnabled = false;

		Files    = new SessionFileService(Settings);
		Registry = new SessionRegistry(Settings, Files, new FakeDirectoryLabelService(), new FakeClaudeSessionStatusService());
		Project  = Registry.AddDirectory(Path.Combine(Dir, "proj"));

		Journal   = new TurnJournal(new TurnRecoveryEnv.FixedRun(TurnRecoveryEnv.EarlierRun), Path.Combine(Dir, "journal"));
		Attention = new AttentionService(new AttentionLedgerStore(Path.Combine(Dir, "attention")), Files);
		Drafts    = new DraftService(Path.Combine(Dir, "drafts"));
		Queue     = new SessionTurnQueue(Bus);
		Router    = TestEngines.Claude(streaming?.Invoke(Settings) ?? Streaming, Process, Files, Settings, new RecordingSessionStatusService(), new Lazy<IAgentMcpServer>(() => new RecordingMcpServer()));

		var profiles = new FakeProfileServiceForTurnService();
		var telegram = new Lazy<ITelegramBridgeService>(() => new RecordingTelegramBridge());
		Turns = new SessionTurnService(Router, Files, Settings, profiles, Registry, new FakeModelServiceForTurnService(), telegram, Attention,
			Tags.Service, new ProfileLabelService(profiles, Settings), journal: Journal, queue: Queue);
		Engine    = new TurnEngine(Files, Registry, Turns, Router, Settings, telegram, Attention, Tags.Service, journal: Journal);
		Scheduler = new SchedulerService(Settings, Turns, Registry);
		Sends     = new SessionSendService(Turns, Registry);
		TurnSends = new TurnSendService(Engine, Registry, queue: Queue);
		Tracker   = new FocusQueueTracker(Queue, Attention);
		Replies   = new AttentionReplyService(Attention, Sends, Tracker);
		Stop      = new SessionStopService(Registry, Turns, Queue, Engine, Router, Files, Attention, Drafts, Settings,
			new Lazy<IHeldDeliveries>(() => Scheduler));
		Mcp = new AgentMcpServer(
			Settings, new Lazy<ISessionTurnService>(() => Turns), new Lazy<ISchedulerService>(() => Scheduler), Registry, Files,
			new FakeModelServiceForTurnService(), tdcpServer: new TdcpServer(null!, null!, "tdcp-test-token"), configMerger: null!,
			new FakeTelegramBridge(), new FakeNotificationService(), new FakeDirectoryLabelService(), Attention, TagTestEnv.Unused(),
			stopService: new Lazy<ISessionStopService>(() => Stop));
	}

	public string Dir { get; }
	public AppSettingsService Settings { get; }
	public SessionFileService Files { get; }
	public SessionRegistry Registry { get; }
	public DirectoryNodeModel Project { get; }
	public TurnJournal Journal { get; }
	public AttentionService Attention { get; }
	public DraftService Drafts { get; }
	public TagTestEnv Tags { get; } = new();
	public RecordingBus Bus { get; } = new();
	public SessionTurnQueue Queue { get; }
	public GateProcessManager Process { get; } = new();
	public ScriptedStreamingManager Streaming { get; } = new();
	public SessionEngineRegistry Router { get; }
	public SessionTurnService Turns { get; }
	public TurnEngine Engine { get; }
	public SchedulerService Scheduler { get; }
	public SessionSendService Sends { get; }
	public TurnSendService TurnSends { get; }
	public FocusQueueTracker Tracker { get; }
	public AttentionReplyService Replies { get; }
	public SessionStopService Stop { get; }
	public AgentMcpServer Mcp { get; }

	public SessionNodeModel Session(string name, SessionNodeModel? supervisor = null)
	{
		var node = Registry.AddSession(Project, name);
		if (supervisor != null)
		{
			node.SupervisorNodeId   = supervisor.NodeId;
			node.OrchestrationDepth = supervisor.OrchestrationDepth + 1;
		}

		return node;
	}

	public Task<TurnResultModel> Run(SessionNodeModel node, string prompt, TurnSource source = TurnSource.Web, TurnOriginModel? origin = null) =>
		Turns.RunTurnAsync(node, prompt, source, null, CancellationToken.None, origin);

	/// <summary>Starts a turn and waits until its process runs.</summary>
	public async Task<Task<TurnResultModel>> Block(SessionNodeModel node, string prompt = "long task")
	{
		var before = Process.Launches.Count;
		var turn = Run(node, prompt);
		await Waits.Until(() => Process.Launches.Count > before);
		return turn;
	}

	public Task WaitQueued(SessionNodeModel node, int count) => Waits.Until(() => Queue.Waiting(node.NodeId).Count == count);

	public Task Idle(params SessionNodeModel[] nodes) =>
		Waits.Until(() => nodes.All(n => !Queue.IsBusy(n.NodeId) && !Registry.IsSessionRunning(n.NodeId)));

	/// <summary>Stops as the user does and waits for the session to be idle.</summary>
	public async Task<SessionStopOutcome> StopNow(SessionNodeModel node)
	{
		var outcome = await Stop.StopAsync(node.NodeId, StopOrigin.User).Within();
		await Idle(node);
		return outcome;
	}

	public IReadOnlyList<SessionEntryModel> Entries(SessionNodeModel node) => Files.ReadEntries(node.FileName);

	public IReadOnlyList<string> Lines(SessionNodeModel node, string role) => [.. Entries(node).Where(e => e.Role == role).Select(e => e.Content)];

	public IReadOnlyList<string> StoppedLines(SessionNodeModel node) =>
		[.. Lines(node, Constants.SessionFile.RoleSystem).Where(l => l.StartsWith("[Stopped]", StringComparison.Ordinal))];

	public ScheduleModel Delivery(SessionNodeModel node, string text)
	{
		Scheduler.AddOrMergeMailboxDelivery(node.NodeId, "w1", text);
		return Settings.Settings.Schedules.Last(s => s.TargetNodeId == node.NodeId && s.IsMailboxDelivery);
	}

	public ScheduleModel OneShot(SessionNodeModel node, string prompt, ScheduleKind kind = ScheduleKind.At)
	{
		var schedule = new ScheduleModel
		{
			ScheduleId = Guid.NewGuid().ToString("N"), TargetNodeId = node.NodeId, Kind = kind,
			FireAtUtc = DateTimeOffset.UtcNow.AddSeconds(-5), Prompt = prompt,
		};
		Scheduler.AddSchedule(schedule);
		return schedule;
	}

	public void Hold(SessionNodeModel node) => node.HeldSinceUtc = DateTimeOffset.UtcNow;

	public async Task<string> Tool(SessionNodeModel caller, string tool, JsonObject args)
	{
		var result = await Mcp.HandleToolCallAsync(new JsonObject { ["name"] = tool, ["arguments"] = args }, caller);
		return result["content"]![0]!["text"]!.GetValue<string>();
	}

	public Task<string> StopTool(SessionNodeModel caller, SessionNodeModel target) =>
		Tool(caller, "stop_session", new JsonObject { ["nodeId"] = target.NodeId });

	public string Ask(SessionNodeModel node, string title, IReadOnlyList<AttentionQuestionModel>? questions = null)
	{
		var result = Attention.Post(node, [new AttentionPostRequestModel { Kind = AttentionKind.Ask, Title = title, Questions = questions ?? [] }]);
		return result[0].Item.Id;
	}

	public void Dispose()
	{
		foreach (var launch in Process.Launches)
			launch.Released.TrySetResult("done");
		Tags.Dispose();
		try
		{
			Directory.Delete(Dir, recursive: true);
		}
		catch (IOException) { /* a turn that is still ending */ }
		catch (UnauthorizedAccessException) { }
	}
}
