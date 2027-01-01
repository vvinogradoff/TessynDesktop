using System;
using System.Collections.Generic;
using TessynDesktop.Models;
using TessynDesktop.Models.Agent;

namespace TessynDesktop.Services;

/// <summary>Kind of change reported by <see cref="ISessionRegistry.TreeChanged"/>.</summary>
public enum TreeChangeKind
{
    /// <summary>A new session was added by the registry (e.g., orchestration spawn).</summary>
    SessionAdded,
    /// <summary>A session's IsRunning state changed.</summary>
    SessionIsRunningChanged,
    /// <summary>Tree structure or session data was modified and settings were saved.</summary>
    SettingsModified,
    /// <summary>The full tree was reloaded from settings on startup.</summary>
    Reloaded,
    /// <summary>
    /// A daemon method (a remote client) changed the tree structure (add, rename, delete, move). Raised in addition to <see cref="SettingsModified"/>
    /// so a host that projects the tree into view models (the desktop) can tell it must re-project: its own edits update the view models in place.
    /// The remote notification publisher ignores it (<see cref="SettingsModified"/> already published the change).
    /// </summary>
    DaemonMutation,
}

/// <summary>Carries the details of a change raised by <see cref="ISessionRegistry"/>.</summary>
public sealed class TreeChangedEventArgs : EventArgs
{
    public TreeChangeKind Kind { get; init; }

    /// <summary>The session involved in the change (if applicable).</summary>
    public SessionNodeModel? Session { get; init; }

    /// <summary>The parent directory of the new session (for <see cref="TreeChangeKind.SessionAdded"/>).</summary>
    public DirectoryNodeModel? ParentDirectory { get; init; }

    /// <summary>The parent group of the new session (for <see cref="TreeChangeKind.SessionAdded"/>), or null when under a directory.</summary>
    public GroupNodeModel? ParentGroup { get; init; }

    /// <summary>Index of the new session within the parent's <c>Sessions</c> list (for <see cref="TreeChangeKind.SessionAdded"/> raised by <see cref="ISessionRegistry.CreateSessionAfter"/>); null when the session was appended (agent spawns).</summary>
    public int? Index { get; init; }

    /// <summary>The session immediately before the new one in the parent's <c>Sessions</c> list, or null when it is first (only set together with <see cref="Index"/>).</summary>
    public SessionNodeModel? PrecedingSession { get; init; }
}

/// <summary>
/// Owns the authoritative tree of <see cref="DirectoryNodeModel"/>/<see cref="GroupNodeModel"/>/<see cref="SessionNodeModel"/>.
/// Persists via <see cref="IAppSettingsService"/>. Raises <see cref="TreeChanged"/> when the tree changes.
/// Services depend on this interface; ViewModels subscribe to <see cref="TreeChanged"/> and re-project.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface ISessionRegistry
{
    // ── Change notification ───────────────────────────────────────────────────

    event EventHandler<TreeChangedEventArgs> TreeChanged;

    /// <summary>Raised by <see cref="RaiseSessionSettingsChanged"/> after a daemon method changed a session's settings (favourite, streaming mode).</summary>
    event EventHandler<SessionSettingsChangedEventArgs>? SessionSettingsChanged;

    // ── Tree read ─────────────────────────────────────────────────────────────

    /// <summary>The authoritative directory list (same as AppSettings.Settings.Tree).</summary>
    IReadOnlyList<DirectoryNodeModel> Directories { get; }

    // ── UI selection (set by SessionTreeViewModel, read by SchedulerService) ─

    /// <summary>NodeId of the currently selected session in the UI, or null.</summary>
    string? SelectedNodeId { get; set; }

    // ── Initialization ────────────────────────────────────────────────────────

    /// <summary>Backfills NodeId/AgentToken on any sessions missing them, then saves if dirty. Raises <see cref="TreeChangeKind.Reloaded"/>.</summary>
    void LoadFromSettings();

    /// <summary>False until <see cref="LoadFromSettings"/> has completed: nothing may be removed for a missing session before that (FR.14.18).</summary>
    bool IsLoaded => true;

    // ── Lookups ───────────────────────────────────────────────────────────────

    SessionNodeModel? FindModelByNodeId(string nodeId);
    SessionNodeModel? FindModelByAgentToken(string token);

    /// <summary>Finds the session owning a given session file name (FR.21.9 — resolves an appended entry's session).</summary>
    SessionNodeModel? FindModelByFileName(string fileName);

    /// <summary>Finds a directory node by its stable <see cref="DirectoryNodeModel.NodeId"/>; the search runs under the settings lock. Callers that then read the node must hold <see cref="IAppSettingsService.SyncRoot"/>.</summary>
    DirectoryNodeModel? FindDirectoryByNodeId(string nodeId);

    /// <summary>Finds a group node (at any depth) by its stable <see cref="GroupNodeModel.NodeId"/>; the search runs under the settings lock. Callers that then read the node must hold <see cref="IAppSettingsService.SyncRoot"/>.</summary>
    GroupNodeModel? FindGroupByNodeId(string nodeId);

    // ── CRUD – Directory ──────────────────────────────────────────────────────

    DirectoryNodeModel AddDirectory(string path);
    bool TryDeleteDirectory(DirectoryNodeModel directory);

    // ── CRUD – Group ──────────────────────────────────────────────────────────

    GroupNodeModel AddGroup(DirectoryNodeModel parent, string name);
    GroupNodeModel AddGroupToGroup(GroupNodeModel parent, string name);
    bool TryDeleteGroup(DirectoryNodeModel parent, GroupNodeModel group);
    bool TryDeleteGroupFromGroup(GroupNodeModel parent, GroupNodeModel group);
    void RenameGroup(GroupNodeModel group, string newName);

    // ── CRUD – Session ────────────────────────────────────────────────────────

    /// <summary>
    /// Creates a session positioned relative to <paramref name="anchorNodeId"/> in ONE step (one lock, one <c>Save()</c>):
    /// a session anchor (a worker resolves to its top-level supervisor) puts the new session right after it in the same
    /// container's <c>Sessions</c>; a group or directory anchor puts it after the container's last session (FR.1.30). Raises
    /// <see cref="TreeChangeKind.SessionAdded"/> carrying the parent and the index. Returns null when the anchor is not found.
    /// </summary>
    SessionPlacementModel? CreateSessionAfter(string anchorNodeId, string name);

    /// <summary>
    /// FR.15.15: creates a top-level session (no supervisor, depth 0) with <paramref name="settings"/> in ONE step (one lock, one <c>Save()</c>, one
    /// <see cref="TreeChangeKind.SessionAdded"/> carrying the parent and the index), so no client sees it half set up. Placement: right after
    /// <see cref="NewSessionPlacementModel.AfterNodeId"/> (a worker stands for its top-level supervisor); without it, last in the group named
    /// <see cref="NewSessionPlacementModel.GroupName"/> (created when missing) of the directory holding <see cref="NewSessionPlacementModel.WorkingDirectory"/>,
    /// or last in that directory. Returns null, creating nothing, when the anchor or the directory is not found.
    /// </summary>
    SessionPlacementModel? CreateTopLevelSession(NewSessionPlacementModel placement, string name, NewSessionSettingsModel settings);

    SessionNodeModel AddSession(DirectoryNodeModel parent, string name);
    SessionNodeModel AddSessionToGroup(GroupNodeModel parent, string name);
    SessionNodeModel ImportSession(DirectoryNodeModel parent, string name, string fileName, string claudeSessionId);
    SessionNodeModel ImportSessionToGroup(GroupNodeModel parent, string name, string fileName, string claudeSessionId);
    bool TryDeleteSession(DirectoryNodeModel parent, SessionNodeModel session, bool forceDelete = false);
    bool TryDeleteSessionFromGroup(GroupNodeModel parent, SessionNodeModel session, bool forceDelete = false);
    void RenameSession(SessionNodeModel session, string newName);

    // ── Model-level move ──────────────────────────────────────────────────────

    /// <summary>Removes the session from its current model container. Returns the parent directory (or null if not found).</summary>
    DirectoryNodeModel? RemoveSessionFromModel(SessionNodeModel session);
    void InsertSessionIntoDirectory(DirectoryNodeModel parent, SessionNodeModel session, int index);
    void InsertSessionIntoGroup(GroupNodeModel parent, SessionNodeModel session, int index);

    /// <summary>
    /// Moves <paramref name="session"/> in ONE step (one lock, one <c>Save()</c>, one <see cref="TreeChangeKind.SettingsModified"/>) into
    /// <paramref name="targetGroup"/>, or into <paramref name="targetDirectory"/> when the group is null, at <paramref name="index"/> of the
    /// target's <c>Sessions</c> list as it is once the session has left its old container (clamped). The session's working directory follows
    /// the target. Returns false, changing nothing, when the session is not in the tree. The git-origin rule is the caller's (<c>TreeMoveRules</c>).
    /// </summary>
    bool MoveSession(SessionNodeModel session, DirectoryNodeModel targetDirectory, GroupNodeModel? targetGroup, int index);

    /// <summary>
    /// Moves <paramref name="group"/> to <paramref name="index"/> of its parent's <c>Groups</c> list (the parent is <paramref name="parentGroup"/>, or
    /// <paramref name="directory"/> when null) as it is once the group has left the list (clamped), in ONE step (one lock, one <c>Save()</c>, one
    /// <see cref="TreeChangeKind.SettingsModified"/>). Returns false, changing nothing, when the group is not in that parent (FR.1.32).
    /// </summary>
    bool ReorderGroup(DirectoryNodeModel directory, GroupNodeModel? parentGroup, GroupNodeModel group, int index);

    /// <summary>
    /// Re-parents <paramref name="session"/> in ONE step (one lock, one <c>Save()</c>, FR.15.24): <c>SupervisorNodeId</c> and <c>OrchestrationDepth</c> change together
    /// (the new supervisor's depth + 1, or none and 0 when <paramref name="newSupervisor"/> is null), and <c>ModelId</c> too when <paramref name="modelId"/> is given.
    /// The node keeps its place in its list. Raises <see cref="TreeChangeKind.SettingsModified"/>, then <see cref="TreeChangeKind.DaemonMutation"/>, and the
    /// session-settings event when the model was set. Under the same lock it re-checks that the session still has no workers and that the new depth
    /// (read from the supervisor under the lock) is within <c>MaxOrchestrationDepth</c>; a refusal, like a session or supervisor that left the tree, changes
    /// nothing and raises nothing.
    /// </summary>
    ReparentResultModel ReparentSession(SessionNodeModel session, SessionNodeModel? newSupervisor, string? modelId);

    /// <summary>Raises <see cref="TreeChangeKind.SettingsModified"/> after a change to tree data that bypassed the registry (a directory's local tool profile).</summary>
    void RaiseTreeModified();

    /// <summary>Raises <see cref="TreeChangeKind.DaemonMutation"/>: a remote client changed the tree structure and a projecting host must reload it.</summary>
    void RaiseDaemonTreeMutation();

    // ── Orchestration helpers ─────────────────────────────────────────────────

    /// <summary>Creates a new session node for agent orchestration (spawn_session). Thread-safe. Raises <see cref="TreeChangeKind.SessionAdded"/>.</summary>
    SessionNodeModel? CreateSessionForAgent(string workingDir, string name, string? group,
        int orchestrationDepth = 0, string? supervisorNodeId = null);

    /// <summary>
    /// Every session with its Last Activity (session file last-write time) and resumability (FR.21.8, FR.15.13).
    /// The settings lock is held only while session fields are copied.
    /// </summary>
    List<SessionSummaryModel> BuildAgentSessionSummaries();

    /// <summary>
    /// Every session (Worker Sessions included) as a flat snapshot for the Session Tag Index (FR.24.13).
    /// The settings lock is held only while fields are copied.
    /// </summary>
    List<SessionTagIndexSessionModel> SnapshotSessionsForTagIndex();

    /// <summary>
    /// Every session (Worker Sessions included) as the lock-free snapshot the <c>list_sessions</c> listing uses
    /// (FR.15.13), for tools that need Short Node Ids and the <c>You:</c> line (FR.24.15). The settings lock is
    /// held only while fields are copied; no file is touched.
    /// </summary>
    IReadOnlyList<SessionSnapshotModel> SnapshotSessionsForListing();

    /// <summary>One bounded page of the <c>list_sessions</c> listing for <paramref name="callerNodeId"/> (FR.15.13).</summary>
    SessionListPageModel QueryAgentSessions(SessionListQueryModel query, string callerNodeId);

    /// <summary>Resolves a full NodeId or a prefix of at least <see cref="Constants.Agent.NodeIdPrefixMinLength"/> characters to one session (FR.15.13).</summary>
    NodeIdResolutionModel ResolveNodeId(string idOrPrefix);
    IReadOnlySet<string> CollectAllClaudeSessionIds();
    (string directoryLabel, string treePath) GetSessionLocation(SessionNodeModel session);

    // ── Running state ─────────────────────────────────────────────────────────

    /// <summary>
    /// Reference-counted: <c>true</c> adds one running activity, <c>false</c> removes one (never below zero). The session
    /// counts as running while any activity is open, and <see cref="TreeChangeKind.SessionIsRunningChanged"/> is raised
    /// only when the count moves between 0 and 1. Thread-safe.
    /// </summary>
    void SetSessionRunning(string nodeId, bool isRunning);

    /// <summary>Raises <see cref="SessionSettingsChanged"/> for <paramref name="nodeId"/>. Thread-safe.</summary>
    void RaiseSessionSettingsChanged(string nodeId);

    /// <summary>Returns true while a claude process is running for the given node.</summary>
    bool IsSessionRunning(string nodeId);

    /// <summary>
    /// How many workers below <paramref name="nodeId"/> are running right now: direct and nested (a worker's workers count for every supervisor above them), the session itself
    /// not included. The total of all workers ever spawned is the tree's <c>workerCount</c>; this is the active part of it.
    /// </summary>
    int CountRunningWorkers(string nodeId);
}
