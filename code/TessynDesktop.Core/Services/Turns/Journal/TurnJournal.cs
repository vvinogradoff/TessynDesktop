using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Serilog;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// Default <see cref="ITurnJournal"/> (FR.36.1). One JSON file per turn under <c>turn-journal\</c>, each write atomic (temp file, then move) and all of them
/// under one lock, as the elevated-run records are (FR.15.18); an in-memory index of this run's records answers <see cref="TryGetRunning"/>.
/// The root folder, the clock and the run id are constructor parameters, so tests run it over a temp folder with a fake clock.
/// After <see cref="MarkAllStoppedByRestart"/> the journal is frozen (TC.RCV.07): the kills of the orderly stop end the running turns through their
/// normal paths, and none of that may delete a record or change its time.
/// </summary>
/// <remarks>A Singleton, registered once: it owns the folder, the lock and the index for the whole daemon. Created by Claude.</remarks>
public sealed class TurnJournal : ITurnJournal
{
	private readonly IDaemonRunInfo _run;
	private readonly string _root;
	private readonly TimeProvider _clock;
	private readonly ILogger _log;
	private readonly JsonSidecarFile _file = new();

	// The records are written with enum names (JsonSidecarFile), also for the enums of a journaled schedule that carry no converter of their own.
	private static readonly System.Text.Json.JsonSerializerOptions ReadOptions = new()
	{
		Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
	};

	private readonly object _gate = new();
	private readonly Dictionary<string, TurnJournalRecordModel> _current = new(StringComparer.Ordinal);
	private readonly List<Entry> _live = [];
	private readonly HashSet<string> _pendingDeletes = new(StringComparer.Ordinal);
	private readonly HashSet<string> _endedWhileFrozen = new(StringComparer.Ordinal);
	private bool _permanentFreeze;
	private bool _sessionEndFreeze;
	private bool _deleteFailureLogged;

	/// <summary>True while either freeze protects this run's records.</summary>
	private bool Frozen => _permanentFreeze || _sessionEndFreeze;

	/// <inheritdoc />
	public bool IsFrozen
	{
		get { lock (_gate) return Frozen; }
	}

	/// <param name="rootDir">The journal folder; null = <c>&lt;data root&gt;\turn-journal</c>.</param>
	/// <param name="clock">The clock of the time stamps; null = the system clock.</param>
	/// <param name="log">The logger; null = the application log.</param>
	public TurnJournal(IDaemonRunInfo run, string? rootDir = null, TimeProvider? clock = null, ILogger? log = null)
	{
		_run   = run;
		_root  = rootDir ?? Path.Combine(Constants.DataRoot, Constants.TurnRecovery.FolderName);
		_clock = clock ?? TimeProvider.System;
		_log   = log ?? Log.ForContext<TurnJournal>();
	}

	/// <inheritdoc />
	public ITurnJournalEntry Begin(TurnJournalRecordModel record)
	{
		var entry = new Entry(this, record);
		lock (_gate)
		{
			var now = _clock.GetUtcNow().UtcDateTime;
			if (string.IsNullOrEmpty(record.TurnId))
				record.TurnId = Guid.NewGuid().ToString(Constants.Turns.TurnIdFormat);
			record.DaemonRunId = _run.RunId;
			if (record.StartedAtUtc == default)
				record.StartedAtUtc = now;
			record.UpdatedAtUtc = now;
			if (Frozen)
				record.StoppedBy = Constants.TurnRecovery.StoppedByRestart;

			_current[record.TurnId] = record;
			_live.Add(entry);
			WriteLocked(record);
		}
		return entry;
	}

	/// <inheritdoc />
	public bool TryGetRunning(string nodeId, out string? modelId)
	{
		lock (_gate)
		{
			for (var i = _live.Count - 1; i >= 0; i--)
			{
				var record = _live[i].Record;
				// The idle background-task record of a streaming session (FR.36.6) is no running turn.
				if (record.State == TurnJournalState.Running && record.Origin.Kind != TurnJournalKind.BackgroundTasks && string.Equals(record.NodeId, nodeId, StringComparison.Ordinal))
				{
					modelId = record.ModelId;
					return true;
				}
			}
		}
		modelId = null;
		return false;
	}

	/// <inheritdoc />
	public void MarkAllStoppedByRestart()
	{
		lock (_gate)
		{
			_permanentFreeze = true;
			MarkAllLocked();
		}
	}

	/// <inheritdoc />
	public void FreezeForSessionEnd()
	{
		lock (_gate)
		{
			_sessionEndFreeze = true;
			MarkAllLocked();
		}
	}

	/// <inheritdoc />
	public void UnfreezeAfterCancelledSessionEnd()
	{
		lock (_gate)
		{
			if (_permanentFreeze || !_sessionEndFreeze)
				return;
			_sessionEndFreeze = false;

			foreach (var turnId in _endedWhileFrozen)
				DeleteLocked(turnId);
			_endedWhileFrozen.Clear();

			foreach (var record in _current.Values)
			{
				record.StoppedBy = null;
				WriteLocked(record);
			}
		}
	}

	/// <inheritdoc />
	public void SetConversationIdOfRunningTurn(string nodeId, string conversationId)
	{
		lock (_gate)
		{
			for (var i = _live.Count - 1; i >= 0; i--)
			{
				var record = _live[i].Record;
				if (record.State == TurnJournalState.Running && record.Origin.Kind != TurnJournalKind.BackgroundTasks && string.Equals(record.NodeId, nodeId, StringComparison.Ordinal))
				{
					_live[i].SetConversationIdLocked(conversationId);
					return;
				}
			}
		}
	}

	private void MarkAllLocked()
	{
		var now = _clock.GetUtcNow().UtcDateTime;
		foreach (var record in _current.Values)
		{
			record.StoppedBy    = Constants.TurnRecovery.StoppedByRestart;
			record.UpdatedAtUtc = now;
			WriteLocked(record);
		}
	}

	/// <inheritdoc />
	public IReadOnlyList<TurnJournalRecordModel> LoadInterrupted(string currentRunId)
	{
		var found = new List<TurnJournalRecordModel>();
		lock (_gate)
		{
			if (!Directory.Exists(_root))
				return found;

			foreach (var path in Directory.EnumerateFiles(_root, "*" + Constants.TurnRecovery.RecordFileExtension))
			{
				TurnJournalRecordModel? record;
				try
				{
					record = System.Text.Json.JsonSerializer.Deserialize<TurnJournalRecordModel>(File.ReadAllText(path), ReadOptions);
					if (record == null || string.IsNullOrEmpty(record.TurnId))
						throw new System.Text.Json.JsonException("The record has no turn id.");
				}
				catch (Exception ex)
				{
					// Once: the file is renamed, so the next start does not meet it again (the *.json filter skips it).
					_log.Warning(ex, "Turn journal: the record {Path} cannot be read; it is renamed to .bad", path);
					try
					{
						File.Move(path, path + Constants.TurnRecovery.BadFileExtension, overwrite: true);
					}
					catch (Exception moveEx)
					{
						_log.Warning(moveEx, "Turn journal: could not rename {Path}", path);
					}
					continue;
				}

				if (!string.Equals(record.DaemonRunId, currentRunId, StringComparison.Ordinal))
					found.Add(record);
			}
		}
		return found.OrderBy(r => r.StartedAtUtc).ToList();
	}

	/// <inheritdoc />
	public void Remove(string turnId)
	{
		lock (_gate)
		{
			// The freeze protects only this run's records; those of earlier runs are recovery's to delete (an interrupted turn must not be resumed twice).
			if (Frozen && _current.ContainsKey(turnId))
				return;
			DeleteLocked(turnId);
		}
	}

	private string PathOf(string turnId) => Path.Combine(_root, turnId + Constants.TurnRecovery.RecordFileExtension);

	/// <summary>A failed write is logged, never thrown: the journal must not break the turn it describes.</summary>
	private void WriteLocked(TurnJournalRecordModel record)
	{
		RetryPendingDeletesLocked();
		try
		{
			_file.Write(PathOf(record.TurnId), record);
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "Turn journal: could not write the record of turn {TurnId}", record.TurnId);
		}
	}

	/// <summary>
	/// Deletes the record file. A failed delete (a virus scanner or indexer holds the file) is retried a few times; if it still fails the id is kept and tried
	/// again on the next write or delete, because a finished turn's record that survives would be resumed at the next start.
	/// </summary>
	private void DeleteLocked(string turnId)
	{
		_current.Remove(turnId);
		RetryPendingDeletesLocked();
		if (TryDeleteFile(turnId, Constants.TurnRecovery.DeleteAttempts))
			return;

		_pendingDeletes.Add(turnId);
		if (!_deleteFailureLogged)
		{
			_deleteFailureLogged = true;
			_log.Warning("Turn journal: could not delete the record of turn {TurnId}; it is retried at the next journal write", turnId);
		}
	}

	private bool TryDeleteFile(string turnId, int attempts)
	{
		for (var attempt = 1; attempt <= attempts; attempt++)
		{
			try
			{
				File.Delete(PathOf(turnId));
				return true;
			}
			catch (Exception) when (attempt < attempts)
			{
				System.Threading.Thread.Sleep(Constants.TurnRecovery.DeleteBackoffMilliseconds * attempt);
			}
			catch (Exception)
			{
				return false;
			}
		}
		return false;
	}

	private void RetryPendingDeletesLocked()
	{
		if (_pendingDeletes.Count == 0)
			return;
		foreach (var turnId in _pendingDeletes.ToList())
		{
			if (TryDeleteFile(turnId, 1))
				_pendingDeletes.Remove(turnId);
		}
	}

	private sealed class Entry : ITurnJournalEntry
	{
		private readonly TurnJournal _owner;
		private bool _ended;

		public Entry(TurnJournal owner, TurnJournalRecordModel record)
		{
			_owner = owner;
			Record = record;
		}

		public TurnJournalRecordModel Record { get; }

		public string TurnId => Record.TurnId;

		public void SetConversationId(string conversationId) => Mutate(r => r.ConversationId = conversationId);

		public void AddProcess(int pid, DateTime startTimeUtc, ProcessKind kind) =>
			Mutate(r => r.Processes.Add(new TurnJournalProcessModel { Pid = pid, StartTimeUtc = startTimeUtc.ToUniversalTime(), ProcessKind = kind }));

		public void SetBackgroundTasks(IReadOnlyList<TurnJournalBackgroundTaskModel> tasks) =>
			Mutate(r => r.BackgroundTasks = [.. tasks]);

		public void SetProfileId(string? profileId) => Mutate(r => r.ProfileId = profileId);

		public void Redirect(string? modelId, TurnJournalPath path) => Mutate(r =>
		{
			r.ModelId = modelId;
			r.Path    = path;
		});

		public void MarkRunning() => Mutate(r => r.State = TurnJournalState.Running);

		public void Complete(bool endedCleanly = false)
		{
			lock (_owner._gate)
			{
				if (_ended)
					return;
				_ended = true;
				_owner._live.Remove(this);
				if (!_owner.Frozen || endedCleanly)
					_owner.DeleteLocked(Record.TurnId);
				else if (!_owner._permanentFreeze)
					_owner._endedWhileFrozen.Add(Record.TurnId); // a cancelled shutdown deletes it
			}
		}

		/// <summary>Like <see cref="SetConversationId"/>, for a caller that already holds the journal's lock.</summary>
		public void SetConversationIdLocked(string conversationId)
		{
			if (_ended || _owner.Frozen)
				return;
			Record.ConversationId = conversationId;
			Record.UpdatedAtUtc   = _owner._clock.GetUtcNow().UtcDateTime;
			_owner.WriteLocked(Record);
		}

		public void Dispose()
		{
			lock (_owner._gate)
			{
				if (_ended)
					return;
				_ended = true;
				_owner._live.Remove(this);
			}
		}

		/// <summary>Applies one change, stamps the update time and writes. Nothing after the entry ended or the journal froze.</summary>
		private void Mutate(Action<TurnJournalRecordModel> change)
		{
			lock (_owner._gate)
			{
				if (_ended || _owner.Frozen)
					return;
				change(Record);
				Record.UpdatedAtUtc = _owner._clock.GetUtcNow().UtcDateTime;
				_owner.WriteLocked(Record);
			}
		}
	}
}
