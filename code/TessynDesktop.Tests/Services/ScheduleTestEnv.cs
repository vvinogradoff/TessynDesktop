using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Tests.Codex.Fakes;

namespace TessynDesktop.Tests.Services;

/// <summary>The scheduler over real settings and a real attention ledger in a temp folder, with a fake clock, fake turns and recorded notifications.</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class ScheduleTestEnv : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "schedule-tests-" + Guid.NewGuid().ToString("N"));

	public ScheduleTestEnv()
	{
		Directory.CreateDirectory(_dir);
		Settings  = new AppSettingsService(_dir);
		Attention = new AttentionService(new AttentionLedgerStore(Path.Combine(_dir, "attention")), new RecordingSessionFileService(), Clock);
		Journal   = new TurnJournal(new Turns.TurnRecoveryEnv.FixedRun("run-1"), Path.Combine(_dir, "journal"), Clock);
		Top       = Session("top");
		Scheduler = Build();
	}

	public ManualTimerTimeProvider Clock { get; } = new();
	public FakeSessionRegistry Registry { get; } = new();
	public ScheduleTestTurns Turns { get; } = new();
	public ScheduleTestChannels Channels { get; } = new();
	public AppSettingsService Settings { get; private set; }
	public AttentionService Attention { get; }
	public TurnJournal Journal { get; }
	public SchedulerService Scheduler { get; private set; }
	public SessionNodeModel Top { get; }
	public List<ScheduledRunEndedEventArgs> Ended { get; } = [];

	public DateTimeOffset Now => Clock.GetUtcNow();

	/// <summary>A copy taken under the lock: the scheduler changes the list on other threads.</summary>
	public IReadOnlyList<ScheduleModel> Rows { get { lock (Settings.SyncRoot) return [.. Settings.Settings.Schedules]; } }

	public SessionNodeModel Session(string id, string? supervisor = null)
	{
		var node = new SessionNodeModel { NodeId = id, Name = id, FileName = id + ".txt", SupervisorNodeId = supervisor, OrchestrationDepth = supervisor == null ? 0 : 1 };
		Registry.AddNode(node);
		return node;
	}

	private SchedulerService Build()
	{
		var scheduler = new SchedulerService(Settings, Turns, Registry,
			alerts: new ScheduleAlertService(Attention, Registry, new Lazy<IUserMessageChannels>(() => Channels)), journal: Journal, time: Clock);
		scheduler.ScheduledRunEnded += (_, e) => Ended.Add(e);
		return scheduler;
	}

	/// <summary>A daemon restart: the settings are read from disk again by a new scheduler.</summary>
	public SchedulerService Restart()
	{
		Settings = new AppSettingsService(_dir);
		Settings.Load();
		return Scheduler = Build();
	}

	public ScheduleModel OneShot(string id = "one", string prompt = "do the work", string target = "top", string note = "check") =>
		Add(new ScheduleModel { ScheduleId = id, TargetNodeId = target, Kind = ScheduleKind.At, FireAtUtc = Now, Prompt = prompt, Note = note });

	public ScheduleModel Cron(string expression = "0 * * * *", string id = "cron", string target = "top", int fireCount = 0, int maxFires = 0, bool explicitLimit = false) =>
		Add(new ScheduleModel
		{
			ScheduleId = id, TargetNodeId = target, Kind = ScheduleKind.Cron, CronExpression = expression, FireAtUtc = Now,
			Prompt = "watch", Note = "watcher", FireCount = fireCount, MaxFires = maxFires, IsExplicitLimit = explicitLimit,
		});

	public ScheduleModel Add(ScheduleModel schedule)
	{
		lock (Settings.SyncRoot)
			Settings.Settings.Schedules.Add(schedule);
		Settings.Save();
		return schedule;
	}

	/// <summary>Moves the clock to the next due time of the row and polls. The fake turns end within the call.</summary>
	public void RunNext(string id)
	{
		var due = Rows.Single(s => s.ScheduleId == id).NextDueUtc()!.Value;
		if (due > Now)
			Clock.Advance(due - Now);
		Scheduler.Poll();
	}

	public IReadOnlyList<AttentionItemModel> Items(string nodeId = "top") => Attention.GetItems(nodeId);

	public IReadOnlyList<AttentionItemModel> OpenItems(string nodeId = "top") => [.. Items(nodeId).Where(i => i.Status == AttentionStatus.Open)];

	public void Dispose()
	{
		Scheduler.Stop();
		try { Directory.Delete(_dir, recursive: true); }
		catch (IOException) { }
		catch (UnauthorizedAccessException) { }
	}
}
