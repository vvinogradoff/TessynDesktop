using System;

namespace TessynDesktop.Models;

/// <summary>One delivery of a schedule or Mailbox Delivery and how it ended.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ScheduledRunEndedEventArgs : EventArgs
{
	public required string ScheduleId { get; init; }

	public required string TargetNodeId { get; init; }

	public required bool IsMailboxDelivery { get; init; }

	public required string Note { get; init; }

	public required ScheduledRunOutcome Outcome { get; init; }
}
