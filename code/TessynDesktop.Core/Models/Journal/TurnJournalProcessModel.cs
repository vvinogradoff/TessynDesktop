using System;

namespace TessynDesktop.Models;

/// <summary>A process of a journaled turn: the pid plus the process start time identify it, so a reused pid is never mistaken for it (FR.36.2).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnJournalProcessModel
{
	/// <summary>The operating-system process id.</summary>
	public int Pid { get; set; }

	/// <summary>The process start time, UTC.</summary>
	public DateTime StartTimeUtc { get; set; }

	/// <summary>Which process it is.</summary>
	public ProcessKind ProcessKind { get; set; }
}
