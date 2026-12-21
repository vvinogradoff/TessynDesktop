namespace TessynDesktop;

public static partial class Constants
{
	/// <summary>
	/// The turn journal and the recovery after a restart (FR.36): the folder, the waits, the settings limits, the reasons, the SYSTEM lines and the resume prompts.
	/// The texts are word for word those of FR.36.3 and FR.36.4 and are plain ASCII.
	/// </summary>
	/// <remarks>Created by Claude</remarks>
	public static class TurnRecovery
	{
		// ── Journal (FR.36.1) ──
		/// <summary>The folder under the data root; one <c>&lt;turnId&gt;.json</c> per turn.</summary>
		public const string FolderName = "turn-journal";

		public const string RecordFileExtension = ".json";

		/// <summary>The <c>StoppedBy</c> value an orderly stop writes.</summary>
		public const string StoppedByRestart = "restart";

		// ── Waits (FR.36.3) ──
		/// <summary>How long a Claude orphan may finish by itself before it is stopped.</summary>
		public const int OrphanWaitSeconds = 120;

		/// <summary>How long recovery waits for a Codex app-server to be gone before it stops it.</summary>
		public const int CodexSettleSeconds = 5;

		/// <summary>How often recovery looks at a Claude orphan while it waits for it to end.</summary>
		public const int OrphanPollSeconds = 1;

		/// <summary>The process start time of a journaled pid may differ by this much from the one the system reports (rounding).</summary>
		public const int ProcessStartToleranceSeconds = 2;

		/// <summary>How long a stopped orphan is given to be gone.</summary>
		public const int KillWaitSeconds = 5;

		/// <summary>A record file that cannot be read is renamed with this extension appended, once.</summary>
		public const string BadFileExtension = ".bad";

		/// <summary>A failed delete of a record file is tried this often, with a growing pause, before it is left for the next journal write.</summary>
		public const int DeleteAttempts = 3;
		public const int DeleteBackoffMilliseconds = 20;

		/// <summary>The process id of the Windows System process, whose start time is the boot time.</summary>
		public const int SystemProcessId = 4;

		/// <summary>Recovery's delay after the start, so the daemon is fully up.</summary>
		public const int StartDelaySeconds = 15;

		// ── Log (FR.36.9) ──
		public const string OrphanNone = "none";
		public const string OrphanWaited = "waited";
		public const string OrphanStopped = "stopped";

		/// <summary>One line per decision. No prompt text.</summary>
		public const string DecisionLogTemplate = "Turn recovery: node {NodeId}, kind {Kind}, interrupted {InterruptedAtUtc:o}, reason '{Reason}', resumed {Resumed}, why not '{Why}', orphan {Orphan}";

		// ── Settings (FR.36.7) ──
		public const bool DefaultResumeInterruptedTurns = true;
		public const int DefaultResumeMaxAgeHours = 24;
		public const int MinResumeMaxAgeHours = 1;
		public const int MaxResumeMaxAgeHours = 720;
		public const int DefaultResumeMaxAttempts = 1;
		public const int MinResumeMaxAttempts = 1;
		public const int MaxResumeMaxAttempts = 5;

		// ── Reasons (FR.36.3 step 3) ──
		public const string ReasonPcRestarted = "the PC restarted";
		public const string ReasonTessynRestarted = "Tessyn restarted";
		public const string ReasonStoppedUnexpectedly = "Tessyn stopped unexpectedly";

		// ── The why of "Not resumed" (FR.36.3 step 4) ──
		public const string WhyOffInSettings = "resuming interrupted turns is off in Settings";

		/// <summary>Arg 0 = the maximum age in hours.</summary>
		public const string WhyTooOldFormat = "it is older than {0} hours";

		public const string WhyAttemptCapReached = "it was interrupted again after being resumed";

		public const string WhyOnHold = "the session was stopped and is on hold";

		/// <summary>Logged only; no SYSTEM line is written for it.</summary>
		public const string WhySessionGone = "the session no longer exists";

		// ── The SYSTEM line (FR.36.3 step 5); the time is <see cref="TimeFormat"/> ──
		public const string TimeFormat = "HH:mm";

		/// <summary>Arg 0 = the time, arg 1 = the reason.</summary>
		public const string SystemResumedFormat = "[Interrupted] This turn stopped at {0} because {1}. Resuming it.";

		/// <summary>Arg 0 = the time, arg 1 = the reason, arg 2 = the why.</summary>
		public const string SystemNotResumedFormat = "[Interrupted] This turn stopped at {0} because {1}. Not resumed: {2}. Send a message to continue.";

		/// <summary>The first sentence for a queued send; arg 0 = the time, arg 1 = the reason. It is followed by <see cref="SystemResumingSuffix"/> or <see cref="SystemNotResumedSuffixFormat"/>.</summary>
		public const string SystemQueuedSentenceFormat = "[Interrupted] A message waiting to be sent was held when Tessyn stopped at {0} because {1}.";

		/// <summary>Follows a first sentence (a queued send's); the turn variant is <see cref="SystemResumedFormat"/>.</summary>
		public const string SystemResumingSuffix = " Resuming it.";

		/// <summary>Follows a first sentence; arg 0 = the why.</summary>
		public const string SystemNotResumedSuffixFormat = " Not resumed: {0}. Send a message to continue.";

		/// <summary>Appended, after a space, to the line of a streaming session.</summary>
		public const string SystemStreamingSuffix = "Its streaming process ended; its background tasks were stopped.";

		// ── The resume prompts (FR.36.4) ──
		/// <summary>The base; arg 0 = the time, arg 1 = the reason.</summary>
		public const string PromptBaseFormat = "[Resumed] Your previous turn was interrupted at {0} because {1}. Continue where you left off. Check what was already done (files, git status, your workers' sessions) before you redo anything: an interrupted command may already have taken effect.";

		/// <summary>Appended to the base when the record has no conversation id at all; arg 0 = the clean prompt.</summary>
		public const string PromptTaskSuffixFormat = "\n\nYour task was:\n{0}";

		/// <summary>Appended to the base for a schedule, a mailbox delivery or an elevated-run outcome; arg 0 = the composed prompt.</summary>
		public const string PromptComposedSuffixFormat = "\n\nYou were handling this when it stopped:\n{0}";

		/// <summary>Appended to the base for a supervisor some of whose workers are also resumed; arg 0 = their names, comma separated.</summary>
		public const string PromptWorkersSuffixFormat = "\n\nThese workers of yours were also interrupted and are being resumed; their results will reach you as worker results. Do not send their tasks again: {0}.";

		/// <summary>A queued send; arg 0 = the time, arg 1 = the reason, arg 2 = the clean prompt.</summary>
		public const string PromptQueuedFormat = "[Resumed] This message was waiting to be sent when Tessyn stopped at {0} ({1}); it is sent now:\n{2}";

		/// <summary>An idle streaming session with background tasks; arg 0 = the time, arg 1 = the reason, arg 2 = the task descriptions.</summary>
		public const string PromptBackgroundTasksFormat = "[Resumed] Your streaming process ended at {0} because {1}, and the background tasks running in it were stopped: {2}. Check them and restart what you still need.";

		/// <summary>Separates the names and the task descriptions in a prompt.</summary>
		public const string ListSeparator = ", ";
	}
}
