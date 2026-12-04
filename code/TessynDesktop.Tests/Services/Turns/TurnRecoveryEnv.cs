using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Tests.Codex.Fakes;

namespace TessynDesktop.Tests.Services.Turns;

/// <summary>
/// The fixture R of TC.RCV.01: records of an earlier run written as files, a fake clock (<see cref="ManualTimerTimeProvider"/>), a fake process checker
/// (pid plus start time), a fake boot time, a recording turn service and router, and the real journal and recovery service over them. The shared
/// <see cref="Events"/> list holds what happened, in order, each with the fake clock's time.
/// </summary>
/// <remarks>Created by Claude</remarks>
internal sealed class TurnRecoveryEnv : IDisposable
{
	public const string EarlierRun = "run-earlier";
	public const string CurrentRun = "run-now";

	private readonly string _dir = Path.Combine(Path.GetTempPath(), "tessyn-recovery-" + Guid.NewGuid().ToString("N"));
	private readonly JsonSidecarFile _file = new();
	private readonly Dictionary<string, SessionNodeModel> _nodes = new(StringComparer.Ordinal);

	public TurnRecoveryEnv(int? maxConcurrent = null)
	{
		Directory.CreateDirectory(_dir);
		Settings = new AppSettingsService(_dir);
		Settings.Settings.SessionFilesRoot = _dir;
		Journal    = new TurnJournal(new FixedRun(CurrentRun), Path.Combine(_dir, "journal"), Clock);
		Processes  = new FakeProcesses(this);
		Turns      = new RecordingTurns(this);
		Router     = new RecordingRouter(this);
		Files      = new RecordingFiles(this);
		LogSink    = new ListSink();
		Service    = new TurnRecoveryService(Journal, new FixedRun(CurrentRun), Settings, id => _nodes.GetValueOrDefault(id), Files, Turns, Processes, Boot, Router,
			Clock, maxConcurrent, new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(LogSink).CreateLogger());
		Boot.LastBootUtc = Clock.GetUtcNow() - TimeSpan.FromDays(30);
	}

	public ManualTimerTimeProvider Clock { get; } = new();
	public AppSettingsService Settings { get; }
	public TurnJournal Journal { get; }
	public FakeProcesses Processes { get; }
	public FakeBoot Boot { get; } = new();
	public RecordingTurns Turns { get; }
	public RecordingRouter Router { get; }
	public RecordingFiles Files { get; }
	public ListSink LogSink { get; }
	public TurnRecoveryService Service { get; }
	public List<string> Events { get; } = [];
	public DateTimeOffset T0 { get; } = new ManualTimerTimeProvider().GetUtcNow();

	public void Log(string text)
	{
		lock (Events)
			Events.Add($"{(int)(Clock.GetUtcNow() - T0).TotalSeconds}s {text}");
	}

	public SessionNodeModel AddNode(string id, int depth = 0, string? supervisor = null, bool streaming = false, string? fileName = null)
	{
		var node = new SessionNodeModel
		{
			NodeId = id, Name = id, FileName = fileName ?? id + ".txt", WorkingDirectory = @"C:\proj", OrchestrationDepth = depth,
			SupervisorNodeId = supervisor, IsStreamingMode = streaming,
		};
		_nodes[id] = node;
		return node;
	}

	/// <summary>A record an earlier run left behind, interrupted <paramref name="ago"/> before the fake clock's now.</summary>
	public TurnJournalRecordModel Leave(string turnId, string nodeId, TimeSpan? ago = null, TurnJournalKind kind = TurnJournalKind.User, string? conversationId = "conv-1",
		TurnJournalState state = TurnJournalState.Running, int attempt = 0, string? stoppedBy = null, string prompt = "the task", Action<TurnJournalRecordModel>? more = null)
	{
		var record = new TurnJournalRecordModel
		{
			TurnId = turnId, NodeId = nodeId, SessionFile = nodeId + ".txt", DaemonRunId = EarlierRun,
			StartedAtUtc = Clock.GetUtcNow().UtcDateTime - (ago ?? TimeSpan.FromHours(1)) - TimeSpan.FromMinutes(5),
			UpdatedAtUtc = Clock.GetUtcNow().UtcDateTime - (ago ?? TimeSpan.FromHours(1)),
			State = state, Path = TurnJournalPath.Headless, TurnSource = TurnSource.User,
			Origin = new TurnOriginModel { Kind = kind }, Prompt = prompt, ModelId = "model-x", Effort = "high", ProfileId = "default", EngineId = "claude",
			ConversationId = conversationId, ResumeAttempt = attempt, StoppedBy = stoppedBy,
		};
		more?.Invoke(record);
		_file.Write(Path.Combine(_dir, "journal", turnId + ".json"), record);
		return record;
	}

	public void LeaveCurrent(string turnId, string nodeId)
	{
		var record = new TurnJournalRecordModel { TurnId = turnId, NodeId = nodeId, DaemonRunId = CurrentRun };
		_file.Write(Path.Combine(_dir, "journal", turnId + ".json"), record);
	}

	public bool RecordExists(string turnId) => File.Exists(Path.Combine(_dir, "journal", turnId + ".json"));

	/// <summary>Runs the recovery pass on the fake clock: one second per step, until it ends.</summary>
	public async Task RunAsync()
	{
		var run      = Service.RunAsync(CancellationToken.None);
		var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
		while (!run.IsCompleted)
		{
			if (DateTime.UtcNow > deadline)
				throw new TimeoutException("the recovery pass did not end");
			Clock.Advance(TimeSpan.FromSeconds(1));
			await Task.Delay(1);
		}
		await run;
	}

	public IEnumerable<string> SystemLines(string nodeId) =>
		Files.Appended.Where(a => a.File == nodeId + ".txt" && a.Role == Constants.SessionFile.RoleSystem).Select(a => a.Text);

	public void Dispose()
	{
		if (Directory.Exists(_dir))
			Directory.Delete(_dir, recursive: true);
	}

	public sealed class FixedRun : IDaemonRunInfo
	{
		public FixedRun(string id) => RunId = id;
		public string RunId { get; }
		public int ProcessId => 1;
	}

	public sealed class FakeBoot : IBootTimeProvider
	{
		public DateTimeOffset LastBootUtc { get; set; }
	}

	public sealed class ListSink : ILogEventSink
	{
		public List<LogEvent> Events { get; } = [];

		public void Emit(LogEvent logEvent)
		{
			lock (Events)
				Events.Add(logEvent);
		}

		public List<string> Messages() { lock (Events) return Events.Select(e => e.RenderMessage()).ToList(); }
	}

	public sealed class FakeProcesses : IProcessIdentityChecker
	{
		private readonly TurnRecoveryEnv _env;
		private readonly Dictionary<int, (DateTime Start, DateTimeOffset? Until, bool Killed)> _processes = [];

		public FakeProcesses(TurnRecoveryEnv env) => _env = env;

		/// <summary>A process alive for <paramref name="aliveFor"/> from now (null = until it is killed).</summary>
		public void Add(int pid, DateTime start, TimeSpan? aliveFor) =>
			_processes[pid] = (start, aliveFor == null ? null : _env.Clock.GetUtcNow() + aliveFor, false);

		public List<int> Killed { get; } = [];

		public bool IsAlive(int pid, DateTime startTimeUtc) =>
			_processes.TryGetValue(pid, out var p) && !p.Killed && p.Start == startTimeUtc && (p.Until == null || _env.Clock.GetUtcNow() < p.Until);

		public bool TryKillTree(int pid, DateTime startTimeUtc)
		{
			if (!IsAlive(pid, startTimeUtc))
				return true;
			_processes[pid] = _processes[pid] with { Killed = true };
			Killed.Add(pid);
			_env.Log($"kill:{pid}");
			return true;
		}
	}

	public sealed class RecordingFiles : InMemorySessionFileService
	{
		private readonly TurnRecoveryEnv _env;
		public RecordingFiles(TurnRecoveryEnv env) => _env = env;
		public List<(string File, string Role, string Text)> Appended { get; } = [];

		/// <summary>Raised after each append, as the daemon's file tap does for its subscribers (the Telegram mirror, TC.RCV.24).</summary>
		public event Action<string, string, string>? LineAppended;

		public override void AppendMessage(string fileName, string role, string content, string? profileName = null, string? modelId = null, string? effort = null, string? source = null)
		{
			base.AppendMessage(fileName, role, content, profileName, modelId, effort, source);
			lock (Appended)
				Appended.Add((fileName, role, content));
			_env.Log($"line:{fileName}:{content}");
			LineAppended?.Invoke(fileName, role, content);
		}

	}

	public sealed class RecordingTurns : ISessionTurnService
	{
		private readonly TurnRecoveryEnv _env;
		private int _running;

		public RecordingTurns(TurnRecoveryEnv env) => _env = env;

		public List<(string NodeId, string Prompt, TurnSource Source, TurnOptionsModel? Options, TurnOriginModel? Origin)> Runs { get; } = [];
		public int MaxConcurrent { get; private set; }
		public int HoldMs { get; set; }
		public Func<string, TurnResultModel>? Result { get; set; }

		public SemaphoreSlim GetTurnLock(string nodeId) => new(1, 1);

		public Task<TurnResultModel> RunTurnAsync(SessionNodeModel node, string prompt, TurnSource source, CancellationToken cancellationToken = default) =>
			RunTurnAsync(node, prompt, source, null, cancellationToken);

		public async Task<TurnResultModel> RunTurnAsync(SessionNodeModel node, string prompt, TurnSource source, TurnOptionsModel? options,
			CancellationToken cancellationToken = default, TurnOriginModel? origin = null)
		{
			lock (Runs)
			{
				Runs.Add((node.NodeId, prompt, source, options, origin));
				MaxConcurrent = Math.Max(MaxConcurrent, ++_running);
			}
			_env.Log($"run:{node.NodeId}");
			if (HoldMs > 0)
				await Task.Delay(HoldMs, cancellationToken);
			lock (Runs)
				_running--;
			return Result?.Invoke(node.NodeId) ?? new TurnResultModel("answer of " + node.NodeId, "sess");
		}

		public bool CancelTurn(string nodeId) => false;
		public string? ResolveProfileName(SessionNodeModel node) => null;
	}

	public sealed class RecordingRouter : IResumedTurnRouter
	{
		private readonly TurnRecoveryEnv _env;
		public RecordingRouter(TurnRecoveryEnv env) => _env = env;
		public List<(TurnJournalRecordModel Original, TurnResultModel Result)> Routed { get; } = [];
		public bool Throw { get; set; }

		public Task OnResumedTurnCompletedAsync(TurnJournalRecordModel original, TurnResultModel result, CancellationToken ct)
		{
			lock (Routed)
				Routed.Add((original, result));
			_env.Log($"route:{original.NodeId}");
			return Throw ? throw new InvalidOperationException("router failed") : Task.CompletedTask;
		}
	}
}
