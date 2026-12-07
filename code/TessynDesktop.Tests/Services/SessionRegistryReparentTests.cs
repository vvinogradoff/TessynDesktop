using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>TC.15.12: the atomic <see cref="ISessionRegistry.ReparentSession"/> behind <c>move_session</c> (FR.15.24).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class SessionRegistryReparentTests : IDisposable
{
	private readonly string _tempDir;
	private readonly SaveCountingAppSettings _settings;
	private readonly SessionRegistry _registry;
	private readonly List<TreeChangedEventArgs> _events = new();
	private readonly List<string> _settingsEvents = new();

	public SessionRegistryReparentTests()
	{
		_tempDir  = Path.Combine(Path.GetTempPath(), "cm_test_reparent_" + Path.GetRandomFileName());
		Directory.CreateDirectory(_tempDir);
		_settings = new SaveCountingAppSettings(new AppSettingsService(_tempDir));
		_registry = new SessionRegistry(_settings, new FakeSessionFileService(), new FakeDirectoryLabelService(), new FakeClaudeSessionStatusService());
		_registry.TreeChanged            += (_, e) => _events.Add(e);
		_registry.SessionSettingsChanged += (_, e) => _settingsEvents.Add(e.NodeId);
	}

	public void Dispose() => Directory.Delete(_tempDir, recursive: true);

	private DirectoryNodeModel Dir() => _registry.AddDirectory(Path.Combine(_tempDir, "d"));

	[Fact]
	public void Reparent_OneLockOneSave_FieldsTogether()
	{
		var dir = Dir();
		var supervisor = _registry.AddSession(dir, "Sup");
		var moved      = _registry.AddSession(dir, "Moved");
		moved.ModelId           = "claude-opus-5-5";
		moved.Effort            = "high";
		moved.ProfileId         = "p1";
		moved.ProfileName       = "Account A";
		moved.IsStreamingMode   = true;
		moved.PlayCompletionSound = false;
		var directory = moved.WorkingDirectory;
		var saves     = _settings.SaveCount;

		var done = _registry.ReparentSession(moved, supervisor, "claude-sonnet-5-5");

		Assert.Equal(ReparentOutcome.Moved, done.Outcome);
		Assert.Equal(saves + 1, _settings.SaveCount);
		Assert.Equal(supervisor.NodeId, moved.SupervisorNodeId);
		Assert.Equal(1, moved.OrchestrationDepth);
		Assert.Equal("claude-sonnet-5-5", moved.ModelId);
		Assert.Equal("high", moved.Effort);
		Assert.Equal("p1", moved.ProfileId);
		Assert.Equal("Account A", moved.ProfileName);
		Assert.True(moved.IsStreamingMode);
		Assert.False(moved.PlayCompletionSound);
		Assert.Equal(directory, moved.WorkingDirectory);
		Assert.Equal(["Sup", "Moved"], dir.Sessions.Select(s => s.Name));
	}

	[Fact]
	public void Reparent_DepthIsSupervisorPlusOne_AndTopClearsBoth()
	{
		var dir = Dir();
		var top    = _registry.AddSession(dir, "Top");
		var mid    = _registry.AddSession(dir, "Mid");
		var moved  = _registry.AddSession(dir, "Moved");
		_registry.ReparentSession(mid, top, null);

		_registry.ReparentSession(moved, mid, null);
		Assert.Equal(2, moved.OrchestrationDepth);
		Assert.Equal(mid.NodeId, moved.SupervisorNodeId);

		_registry.ReparentSession(moved, null, null);
		Assert.Null(moved.SupervisorNodeId);
		Assert.Equal(0, moved.OrchestrationDepth);
		Assert.Equal(["Top", "Mid", "Moved"], dir.Sessions.Select(s => s.Name));
	}

	[Fact]
	public void Reparent_WithoutModel_LeavesTheModelAlone()
	{
		var dir = Dir();
		var supervisor = _registry.AddSession(dir, "Sup");
		var moved      = _registry.AddSession(dir, "Moved");
		moved.ModelId = "claude-opus-5-5";

		_registry.ReparentSession(moved, supervisor, null);

		Assert.Equal("claude-opus-5-5", moved.ModelId);
	}

	[Fact]
	public void Reparent_RaisesTreeChangedThenDaemonMutation_AndSettingsEventOnlyForAModel()
	{
		var dir = Dir();
		var supervisor = _registry.AddSession(dir, "Sup");
		var moved      = _registry.AddSession(dir, "Moved");
		_events.Clear();

		_registry.ReparentSession(moved, supervisor, null);

		Assert.Equal([TreeChangeKind.SettingsModified, TreeChangeKind.DaemonMutation], _events.Select(e => e.Kind));
		Assert.Empty(_settingsEvents);

		_events.Clear();
		_registry.ReparentSession(moved, null, "claude-haiku-5-5");

		Assert.Equal([TreeChangeKind.SettingsModified, TreeChangeKind.DaemonMutation], _events.Select(e => e.Kind));
		Assert.Equal([moved.NodeId], _settingsEvents);
	}

	[Fact]
	public void Reparent_SessionOrSupervisorNotInTheTree_ChangesNothing_NoSaveNoEvent()
	{
		var dir = Dir();
		var moved = _registry.AddSession(dir, "Moved");
		var ghost = new SessionNodeModel { NodeId = "ghost", Name = "Ghost", FileName = "g.txt" };
		var saves = _settings.SaveCount;
		_events.Clear();

		Assert.Equal(ReparentOutcome.NotInTree, _registry.ReparentSession(moved, ghost, "claude-sonnet-5-5").Outcome);
		Assert.Equal(ReparentOutcome.NotInTree, _registry.ReparentSession(ghost, null, null).Outcome);

		Assert.Null(moved.SupervisorNodeId);
		Assert.Null(moved.ModelId);
		Assert.Equal(saves, _settings.SaveCount);
		Assert.Empty(_events);
	}

	[Fact]
	public void Reparent_SessionGotAWorker_RefusedUnderTheLock_NothingChanged()
	{
		var dir = Dir();
		var supervisor = _registry.AddSession(dir, "Sup");
		var moved      = _registry.AddSession(dir, "Moved");
		var worker     = _registry.AddSession(dir, "Worker");
		worker.SupervisorNodeId   = moved.NodeId;   // a spawn that landed after the caller counted no workers
		worker.OrchestrationDepth = 1;
		var saves = _settings.SaveCount;
		_events.Clear();

		var result = _registry.ReparentSession(moved, supervisor, "claude-sonnet-5-5");

		Assert.Equal(new ReparentResultModel(ReparentOutcome.HasWorkers, WorkerCount: 1), result);
		Assert.Null(moved.SupervisorNodeId);
		Assert.Equal(0, moved.OrchestrationDepth);
		Assert.Null(moved.ModelId);
		Assert.Equal(1, worker.OrchestrationDepth);
		Assert.Equal(saves, _settings.SaveCount);
		Assert.Empty(_events);
		Assert.Empty(_settingsEvents);
	}

	[Fact]
	public void Reparent_DepthReadUnderTheLock_BeyondTheLimit_Refused_NothingChanged()
	{
		var dir = Dir();
		var supervisor = _registry.AddSession(dir, "Sup");
		var moved      = _registry.AddSession(dir, "Moved");
		supervisor.OrchestrationDepth = Constants.Agent.MaxOrchestrationDepth;   // it got deeper since the caller read it
		var saves = _settings.SaveCount;
		_events.Clear();

		var result = _registry.ReparentSession(moved, supervisor, null);

		Assert.Equal(new ReparentResultModel(ReparentOutcome.DepthLimit, SupervisorDepth: Constants.Agent.MaxOrchestrationDepth), result);
		Assert.Null(moved.SupervisorNodeId);
		Assert.Equal(0, moved.OrchestrationDepth);
		Assert.Equal(saves, _settings.SaveCount);
		Assert.Empty(_events);

		supervisor.OrchestrationDepth = Constants.Agent.MaxOrchestrationDepth - 1;   // exactly at the limit is allowed
		Assert.Equal(ReparentOutcome.Moved, _registry.ReparentSession(moved, supervisor, null).Outcome);
		Assert.Equal(Constants.Agent.MaxOrchestrationDepth, moved.OrchestrationDepth);
	}
}
