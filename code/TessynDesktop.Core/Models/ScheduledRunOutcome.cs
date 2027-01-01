namespace TessynDesktop.Models;

/// <summary>How one run of a schedule or Mailbox Delivery ended (FR.14.17).</summary>
/// <remarks>Created by Claude</remarks>
public enum ScheduledRunOutcome
{
	/// <summary>The turn ended without an error.</summary>
	Completed,

	/// <summary>The turn threw, ended in an error or was refused; it is retried.</summary>
	Failed,

	/// <summary>The run failed and retrying has ended.</summary>
	GivenUp,

	/// <summary>A person or a supervisor stopped or removed the turn: neither retried nor reported.</summary>
	Stopped,

	/// <summary>The time limit of a scheduled turn ran out: reported at once, not retried.</summary>
	TimedOut,
}
