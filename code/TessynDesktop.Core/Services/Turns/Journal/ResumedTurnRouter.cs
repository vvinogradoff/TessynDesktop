using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// Routes the result of a resumed turn (FR.36.5). A worker's result goes to its supervisor as a Mailbox Delivery, shaped by the origin's <c>detail</c>
/// (FR.15.21) and merged under the delivery budget (FR.15.22) like any other delivery; a pipeline item's remaining stages run first, one after another
/// on the worker's session, and only the last stage's result is delivered. Each result is its own delivery: no combined document is rebuilt.
/// </summary>
/// <remarks>
/// Created by Claude. Registered as a Singleton: it holds no per-call state, only the process-wide services it calls (the turn service and the
/// scheduler through <see cref="Lazy{T}"/> because both reach back into the turn pipeline, and the session registry).
/// </remarks>
public sealed class ResumedTurnRouter : IResumedTurnRouter
{
	private static readonly ILogger _log = Log.ForContext<ResumedTurnRouter>();

	private readonly Lazy<ISessionTurnService> _turns;
	private readonly Lazy<ISchedulerService>   _scheduler;
	private readonly ISessionRegistry          _registry;

	public ResumedTurnRouter(Lazy<ISessionTurnService> turns, Lazy<ISchedulerService> scheduler, ISessionRegistry registry)
	{
		_turns     = turns;
		_scheduler = scheduler;
		_registry  = registry;
	}

	public async Task OnResumedTurnCompletedAsync(TurnJournalRecordModel original, TurnResultModel result, CancellationToken ct)
	{
		var origin = original.Origin;
		if (origin.Kind is TurnJournalKind.Schedule or TurnJournalKind.MailboxDelivery or TurnJournalKind.ElevatedOutcome)
		{
			_scheduler.Value.CompleteResumedRun(original, result);
			return;
		}

		if (string.IsNullOrEmpty(origin.SupervisorNodeId))
			return;

		var supervisor = _registry.FindModelByNodeId(origin.SupervisorNodeId);
		if (supervisor == null)
		{
			_log.Warning("ResumedTurnRouter: supervisor {Supervisor} of resumed turn {TurnId} no longer exists; the result is dropped", origin.SupervisorNodeId, original.TurnId);
			return;
		}

		// FR.15.25: the supervisor that stopped this worker gets no echo of its own Stop.
		if (result.Stopped?.BySupervisorNodeId == origin.SupervisorNodeId)
			return;

		var workerName = origin.WorkerName ?? string.Empty;
		var brief      = string.Equals(origin.Detail, Constants.Agent.DetailBrief, StringComparison.OrdinalIgnoreCase);

		if (origin.Kind == TurnJournalKind.WorkerPipeline && origin.PipelineRemainingStages is { Count: > 0 } remaining)
			result = await RunRemainingStagesAsync(original, result, remaining, ct);

		// An error with no text still says what went wrong, as send_to_session wait does.
		var text = result.Stopped is { Reason: TurnStopReason.Stopped or TurnStopReason.Removed }
			? TurnQueueTexts.CancelledText(workerName)
			: result.IsError
			? (string.IsNullOrEmpty(result.AssistantText) ? $"Error: {result.ErrorMessage}" : result.AssistantText)
			: AgentMcpServer.ShapeResult(supervisor, workerName, result.AssistantText, brief).Text;
		_scheduler.Value.AddOrMergeResumedMailboxDelivery(supervisor.NodeId, workerName, text);
	}

	/// <summary>
	/// Runs the stages after the interrupted one on the worker's session, as Orchestrated turns, exactly as <c>orchestrate_pipeline</c> does: the conversation
	/// carries the previous stage's output, and only the last stage gets the <c>outputFormat</c>. Stops at the first failing stage and returns its result.
	/// </summary>
	private async Task<TurnResultModel> RunRemainingStagesAsync(
		TurnJournalRecordModel original, TurnResultModel result, List<string> remaining, CancellationToken ct)
	{
		if (result.IsError)
			return result;

		var worker = _registry.FindModelByNodeId(original.NodeId);
		if (worker == null)
		{
			_log.Warning("ResumedTurnRouter: worker session {NodeId} of resumed turn {TurnId} no longer exists; its remaining stages are not run", original.NodeId, original.TurnId);
			return result;
		}

		var origin = original.Origin;
		for (var s = 0; s < remaining.Count; s++)
		{
			var isLast = s == remaining.Count - 1;
			var stage  = isLast ? AgentMcpServer.ApplyOutputFormat(remaining[s], origin.PipelineOutputFormat) : remaining[s];
			var next   = new TurnOriginModel
			{
				Kind                   = TurnJournalKind.WorkerPipeline,
				SupervisorNodeId       = origin.SupervisorNodeId,
				WorkerName             = origin.WorkerName,
				Detail                 = origin.Detail,
				PipelineRemainingStages = remaining.GetRange(s + 1, remaining.Count - s - 1),
				PipelineOutputFormat   = origin.PipelineOutputFormat,
			};

			result = await _turns.Value.RunTurnAsync(worker, stage, TurnSource.Orchestrated, options: null, ct, next);
			if (result.IsError)
				break;
		}

		return result;
	}
}
