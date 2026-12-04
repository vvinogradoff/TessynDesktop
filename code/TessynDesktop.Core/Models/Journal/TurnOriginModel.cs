using System.Collections.Generic;

namespace TessynDesktop.Models;

/// <summary>
/// What a caller hands to a turn so it can be resumed after a restart and its result routed (FR.36.2, FR.36.5). Only <see cref="Kind"/> is required;
/// the callers that own a turn (the MCP server, the scheduler, the mailbox, the elevated-run service) fill the rest.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnOriginModel
{
	/// <summary>What the turn is.</summary>
	public TurnJournalKind Kind { get; set; }

	/// <summary>The supervisor node the result goes to, when the turn is a worker's.</summary>
	public string? SupervisorNodeId { get; set; }

	/// <summary>The worker's name in the supervisor's eyes (the delivery header names it).</summary>
	public string? WorkerName { get; set; }

	/// <summary>The caller's <c>detail</c>, <c>full</c> or <c>brief</c> (FR.15.21); <c>brief</c> caps a resumed worker's result (S5).</summary>
	public string? Detail { get; set; }

	/// <summary>The full composed prompt, for the schedule, mailbox and outcome kinds: the only copy once the delivery row is gone.</summary>
	public string? ComposedPrompt { get; set; }

	/// <summary>The note of the composed prompt (the delivery's note), for the same kinds.</summary>
	public string? Note { get; set; }

	/// <summary>For a pipeline item: the stages still to run after this one, with <c>{{item}}</c> already filled in (A11.Q4).</summary>
	public List<string>? PipelineRemainingStages { get; set; }

	/// <summary>For a pipeline item: the <c>outputFormat</c> of the last stage.</summary>
	public string? PipelineOutputFormat { get; set; }
}
