using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TessynDesktop.Models;

/// <summary>
/// One record of the turn journal, <c>%AppData%\TessynDesktop\turn-journal\&lt;turnId&gt;.json</c> (FR.36.1, FR.36.2). It serializes to readable,
/// indented JSON with the enums as names (the enum types carry their own string converter).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnJournalRecordModel
{
	/// <summary>The turn's id; also the file name.</summary>
	public string TurnId { get; set; } = string.Empty;

	/// <summary>The session node the turn runs on.</summary>
	public string NodeId { get; set; } = string.Empty;

	/// <summary>The session file of the node.</summary>
	public string SessionFile { get; set; } = string.Empty;

	/// <summary>The id of the daemon run that wrote the record; recovery loads the records of other runs.</summary>
	public string DaemonRunId { get; set; } = string.Empty;

	/// <summary>When the turn started (or was queued), UTC.</summary>
	public DateTime StartedAtUtc { get; set; }

	/// <summary>When the record was last updated, UTC; with the session file's last write it gives the interruption time (S1).</summary>
	public DateTime UpdatedAtUtc { get; set; }

	/// <summary>Queued or running.</summary>
	public TurnJournalState State { get; set; }

	/// <summary>The turn path.</summary>
	public TurnJournalPath Path { get; set; }

	/// <summary>What triggered the turn (written as a name; <see cref="Models.TurnSource"/> itself carries no converter).</summary>
	[JsonConverter(typeof(JsonStringEnumConverter))]
	public TurnSource TurnSource { get; set; }

	/// <summary>Where the result goes and what the turn was; <see cref="TurnOriginModel.Kind"/> is the record's kind.</summary>
	public TurnOriginModel Origin { get; set; } = new();

	/// <summary>The clean prompt (without the system prefixes).</summary>
	public string Prompt { get; set; } = string.Empty;

	/// <summary>The model of the turn; null means <c>default</c>.</summary>
	public string? ModelId { get; set; }

	/// <summary>The effort of the turn; null means the default.</summary>
	public string? Effort { get; set; }

	/// <summary>The profile id of the turn; null means the Default profile.</summary>
	public string? ProfileId { get; set; }

	/// <summary>The engine id of the turn (Claude or Codex).</summary>
	public string? EngineId { get; set; }

	/// <summary>The Claude session id from the <c>init</c> event, or the Codex thread id; null until known.</summary>
	public string? ConversationId { get; set; }

	/// <summary>The transcript position at the start, to tell the interrupted turn's partial output apart.</summary>
	public long TranscriptPosition { get; set; }

	/// <summary>The processes of the turn (the claude CLI or the app-server).</summary>
	public List<TurnJournalProcessModel> Processes { get; set; } = [];

	/// <summary>0 for an original turn, +1 for each resume (A11.Q3).</summary>
	public int ResumeAttempt { get; set; }

	/// <summary><c>restart</c> when an orderly stop marked the record (<c>Constants.TurnRecovery.StoppedByRestart</c>); otherwise null.</summary>
	public string? StoppedBy { get; set; }

	/// <summary>The background tasks of a streaming session (FR.36.6).</summary>
	public List<TurnJournalBackgroundTaskModel> BackgroundTasks { get; set; } = [];
}
