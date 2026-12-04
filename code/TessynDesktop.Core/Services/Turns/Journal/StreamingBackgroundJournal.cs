using System;
using System.Collections.Generic;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// The journal side of a streaming session's background work (FR.36.6, S4). It watches the events of a node's persistent process and keeps:
/// <list type="bullet">
/// <item>one <see cref="TurnJournalKind.BackgroundTasks"/> record while the process is idle and the CLI's task list is not empty (it follows each change);</item>
/// <item>one <see cref="TurnJournalPath.BackgroundTask"/> record for a turn the CLI starts by itself when a task finishes, until its result.</item>
/// </list>
/// Every exit the running daemon sees (Stop, toggle off, normal exit, route change) completes the records; a crash leaves them, and the orderly stop freezes the
/// journal, so completing is then a no-op.
/// </summary>
/// <remarks>Not a DI service: owned by the Claude engine, which is a Singleton already. Created by Claude.</remarks>
internal sealed class StreamingBackgroundJournal
{
	private readonly ITurnJournal _journal;
	private readonly ISessionFileService _files;
	private readonly IClaudeStreamingSessionManager _streaming;
	private readonly ISessionModelSettings? _modelSettings;
	private readonly object _gate = new();
	private readonly Dictionary<string, NodeState> _nodes = new(StringComparer.Ordinal);

	public StreamingBackgroundJournal(ITurnJournal journal, ISessionFileService files, IClaudeStreamingSessionManager streaming, ISessionModelSettings? modelSettings)
	{
		_journal       = journal;
		_files         = files;
		_streaming     = streaming;
		_modelSettings = modelSettings;
		_streaming.ProcessExited += ProcessExited;
	}

	private sealed class NodeState
	{
		public IReadOnlyList<TurnJournalBackgroundTaskModel> Tasks = [];
		public ITurnJournalEntry? Idle;
		public ITurnJournalEntry? BackgroundTurn;
		public string? ConversationId;
		public string? LastSummary;
		public bool SeenResult;
	}

	/// <summary>A new process was started for the node: whatever the old one had is gone.</summary>
	public void ProcessStarted(string nodeId) => ProcessExited(nodeId);

	/// <summary>The node's process ended while the daemon runs: a normal end.</summary>
	public void ProcessExited(string nodeId)
	{
		lock (_gate)
		{
			if (!_nodes.Remove(nodeId, out var state))
				return;
			End(ref state.Idle);
			End(ref state.BackgroundTurn);
		}
	}

	/// <summary>One event of the node's process. <paramref name="turnPending"/>: a turn written by the daemon waits for its result.</summary>
	public void Handle(SessionNodeModel node, ClaudeStreamEvent evt, bool turnPending)
	{
		if (evt.Type != Constants.Turns.EventTypes.System && evt.Type != Constants.Turns.EventTypes.Result)
			return;

		lock (_gate)
		{
			if (!_nodes.TryGetValue(node.NodeId, out var state))
				_nodes[node.NodeId] = state = new NodeState();

			if (!string.IsNullOrEmpty(evt.SessionId))
				state.ConversationId = evt.SessionId;

			if (evt.Type == Constants.Turns.EventTypes.Result)
			{
				state.SeenResult = true;
				End(ref state.BackgroundTurn, endedCleanly: !evt.IsError);
				RefreshIdle(node, state);
				return;
			}

			switch (evt.Subtype)
			{
				case Constants.Turns.EventSubtypes.BackgroundTasksChanged:
					state.Tasks = evt.BackgroundTasks ?? [];
					if (turnPending || state.BackgroundTurn != null)
						return; // the record is written when the turn ends
					RefreshIdle(node, state);
					break;

				case Constants.Turns.EventSubtypes.TaskNotification:
					if (!string.Equals(evt.TaskStatus, Constants.StreamingTasks.StoppedStatus, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(evt.Content))
						state.LastSummary = evt.Content;
					break;

				case Constants.Turns.EventSubtypes.Init:
					if (turnPending)
					{
						End(ref state.Idle, endedCleanly: true);
						// A persistent process serves many turns, so the turn's own journal scope can be stale: the init id goes to the node's running turn.
						if (!string.IsNullOrEmpty(evt.SessionId))
							_journal.SetConversationIdOfRunningTurn(node.NodeId, evt.SessionId);
					}
					else if (state.SeenResult && state.BackgroundTurn == null)
						BeginBackgroundTurn(node, state);
					break;
			}
		}
	}

	/// <summary>Idle with tasks: one record that follows the list; idle without: none.</summary>
	private void RefreshIdle(SessionNodeModel node, NodeState state)
	{
		if (state.Tasks.Count == 0)
		{
			End(ref state.Idle, endedCleanly: true);
			return;
		}

		if (state.Idle == null)
		{
			var record = TurnJournalRecords.Create(_files, node, string.Empty, TurnSource.User,
				new TurnOriginModel { Kind = TurnJournalKind.BackgroundTasks }, TurnJournalPath.Interactive, TurnJournalState.Running,
				ModelOf(node), EffortOf(node), Constants.SessionEngines.Claude, state.ConversationId ?? node.ClaudeSessionId);
			state.Idle = _journal.Begin(record);
			AddProcess(state.Idle, node.NodeId);
		}
		else if (state.ConversationId != null)
			state.Idle.SetConversationId(state.ConversationId);

		state.Idle.SetBackgroundTasks(state.Tasks);
	}

	/// <summary>The CLI started a turn by itself (S4): journaled like any turn, kind User (no origin), path background task.</summary>
	private void BeginBackgroundTurn(SessionNodeModel node, NodeState state)
	{
		End(ref state.Idle, endedCleanly: true);
		var prompt = string.IsNullOrWhiteSpace(state.LastSummary)
			? Constants.StreamingTasks.TurnPromptDefault
			: string.Format(Constants.StreamingTasks.TurnPromptFormat, state.LastSummary);
		state.LastSummary = null;

		var record = TurnJournalRecords.Create(_files, node, prompt, TurnSource.User, null, TurnJournalPath.BackgroundTask, TurnJournalState.Running,
			ModelOf(node), EffortOf(node), Constants.SessionEngines.Claude, state.ConversationId ?? node.ClaudeSessionId);
		state.BackgroundTurn = _journal.Begin(record);
		AddProcess(state.BackgroundTurn, node.NodeId);
	}

	private void AddProcess(ITurnJournalEntry entry, string nodeId)
	{
		if (_streaming.GetProcessIdentity(nodeId) is { } identity)
			entry.AddProcess(identity.Pid, identity.StartTimeUtc, ProcessKind.ClaudeCli);
	}

	private string? ModelOf(SessionNodeModel node) => _modelSettings?.ResolveSession(node).ModelId;

	private string? EffortOf(SessionNodeModel node) => _modelSettings?.ResolveSession(node).Effort;

	private static void End(ref ITurnJournalEntry? entry, bool endedCleanly = false)
	{
		if (entry == null)
			return;
		entry.Complete(endedCleanly);
		entry.Dispose();
		entry = null;
	}
}
