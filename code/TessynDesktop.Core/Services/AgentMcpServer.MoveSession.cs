using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// The <c>move_session</c> tool (FR.15.24): an orchestration-level session re-parents a session that has no workers, under another session or to the top level,
/// optionally with a new model. The checks run in the order of the FR; the move is applied under the session's turn lock.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class AgentMcpServer
{
	private async Task<JsonNode> MoveSessionAsync(JsonNode? args, SessionNodeModel callerNode)
	{
		// 1. A worker reports to its supervisor.
		if (callerNode.OrchestrationDepth > 0)
			throw new McpToolException(Constants.MoveSession.WorkerCallerText);

		// 2. Orchestration level, by the tier of the caller's resolved model (FR.16.10).
		var callerModel = GetCallerEffectiveModel(callerNode);
		var callerTier  = TierOf(callerModel);
		if (callerTier < Constants.MoveSession.MinCallerTier)
			throw new McpToolException(string.Format(Constants.MoveSession.CallerTierFormat, callerModel ?? Constants.Remote.DefaultOptionId, callerTier));

		// 3. Arguments and ids (FR.15.13).
		var nodeIdArg = GetOptionalString(args, "nodeId")?.Trim();
		var underArg  = GetOptionalString(args, "under")?.Trim();
		if (string.IsNullOrEmpty(nodeIdArg))
			throw new McpToolException(Constants.MoveSession.NodeIdRequiredText);
		if (string.IsNullOrEmpty(underArg))
			throw new McpToolException(Constants.MoveSession.UnderRequiredText);

		var target        = ResolveSession(nodeIdArg, Constants.MoveSession.SessionNotFoundText);
		var toTop         = string.Equals(underArg, Constants.MoveSession.TopWord, StringComparison.OrdinalIgnoreCase);
		var newSupervisor = toTop ? null : ResolveSession(underArg, Constants.MoveSession.UnderNotFoundText);
		var modelArg      = GetOptionalString(args, "model")?.Trim();

		// 4. Itself.
		if (SameNode(target, callerNode))
			throw new McpToolException(Constants.MoveSession.SelfText);

		// 5. No workers.
		var targetName  = _text.FormatName(target.Name);
		var workerCount = _registry.SnapshotSessionsForListing()
			.Count(s => string.Equals(s.SupervisorNodeId, target.NodeId, StringComparison.OrdinalIgnoreCase));
		if (workerCount > 0)
			throw new McpToolException(string.Format(Constants.MoveSession.HasWorkersFormat, targetName, workerCount));

		// 6. Under itself, and the depth limit.
		if (newSupervisor != null)
		{
			if (SameNode(newSupervisor, target))
				throw new McpToolException(Constants.MoveSession.UnderItselfText);
			if (newSupervisor.OrchestrationDepth + 1 > Constants.Agent.MaxOrchestrationDepth)
				throw new McpToolException(string.Format(Constants.MoveSession.DepthLimitFormat, Constants.Agent.MaxOrchestrationDepth, newSupervisor.OrchestrationDepth));
		}

		// 7. A top-level session that would become a worker must have no open Focus items.
		if (newSupervisor != null && target.OrchestrationDepth == 0)
		{
			var open = _attention.GetItems(target.NodeId).Count(i => i.Status == AttentionStatus.Open);
			if (open > 0)
				throw new McpToolException(string.Format(Constants.MoveSession.OpenFocusItemsFormat, targetName, open));
		}

		// 8. The model: validation, default, engine rule, then the FR.16.13 checks.
		var givenModel = await ValidateMovedSessionModelAsync(callerNode, target, targetName, newSupervisor, modelArg);

		var alreadyThere = IsAlreadyThere(target, newSupervisor);
		var modelChange  = givenModel != null && !string.Equals(givenModel, target.ModelId, StringComparison.OrdinalIgnoreCase) ? givenModel : null;
		if (alreadyThere && modelChange == null)
			return BuildTextContent(string.Format(Constants.MoveSession.NothingChangedFormat, targetName, target.NodeId));

		// 9. Busy: the turn lock with no wait; the move is applied while it is held.
		var oldSupervisor = string.IsNullOrEmpty(target.SupervisorNodeId) ? null : _registry.FindModelByNodeId(target.SupervisorNodeId);
		var moved = TryApplyMoveUnderTurnLock(target, newSupervisor, modelChange)
		            ?? throw new McpToolException(string.Format(Constants.MoveSession.BusyFormat, targetName));

		// The registry re-checks under its lock what the checks above saw earlier (a spawn or another move may have run in between).
		switch (moved.Outcome)
		{
			case ReparentOutcome.HasWorkers:
				throw new McpToolException(string.Format(Constants.MoveSession.HasWorkersFormat, targetName, moved.WorkerCount));
			case ReparentOutcome.DepthLimit:
				throw new McpToolException(string.Format(Constants.MoveSession.DepthLimitFormat, Constants.Agent.MaxOrchestrationDepth, moved.SupervisorDepth));
			case ReparentOutcome.NotInTree:
				throw new McpToolException($"{Constants.MoveSession.SessionNotFoundText}: {target.NodeId}");
		}

		_log.Information("move_session: {Caller} moved {NodeId} under {Supervisor} (model {Model})",
			callerNode.NodeId, target.NodeId, newSupervisor?.NodeId ?? Constants.MoveSession.TopWord, modelChange ?? "-");

		WriteMoveEntries(callerNode, target, targetName, newSupervisor, oldSupervisor, modelChange);

		var result = newSupervisor == null
			? string.Format(Constants.MoveSession.ResultTopFormat, targetName, target.NodeId)
			: string.Format(Constants.MoveSession.ResultWorkerFormat, targetName, target.NodeId, _text.FormatName(newSupervisor.Name), newSupervisor.NodeId, target.OrchestrationDepth);
		if (modelChange != null)
			result += string.Format(Constants.MoveSession.ResultModelFormat, modelChange);
		return BuildTextContent(result);
	}

	/// <summary>True when the session already has the requested supervisor (or is top-level and asked for the top).</summary>
	private static bool IsAlreadyThere(SessionNodeModel target, SessionNodeModel? newSupervisor) =>
		newSupervisor == null
			? string.IsNullOrEmpty(target.SupervisorNodeId) && target.OrchestrationDepth == 0
			: string.Equals(target.SupervisorNodeId, newSupervisor.NodeId, StringComparison.OrdinalIgnoreCase)
			  && target.OrchestrationDepth == newSupervisor.OrchestrationDepth + 1;

	/// <summary>
	/// The model rules of FR.15.24 for the model the moved session will run on. Returns the validated given model (null when none), and throws the refusal.
	/// </summary>
	private async Task<string?> ValidateMovedSessionModelAsync(SessionNodeModel callerNode, SessionNodeModel target, string targetName, SessionNodeModel? newSupervisor, string? modelArg)
	{
		if (string.Equals(modelArg, Constants.Remote.DefaultOptionId, StringComparison.OrdinalIgnoreCase))
			throw new McpToolException(Constants.MoveSession.DefaultModelText);

		var given = ValidateCreatedSessionModel(modelArg);   // catalog, GPT and API checks; null when none was given

		// A session's conversation does not carry over between engines (FR.33, FR.34).
		if (given != null)
		{
			var onGpt = target.EngineId == Constants.SessionEngines.Codex || IsGptModel(target.ModelId);
			var toGpt = IsGptModel(given);
			if (onGpt != toGpt)
				throw new McpToolException(string.Format(Constants.MoveSession.EngineCrossingFormat, targetName,
					onGpt ? Constants.MoveSession.GptEngineName : Constants.MoveSession.ClaudeEngineName, given,
					toGpt ? Constants.MoveSession.GptEngineName : Constants.MoveSession.ClaudeEngineName));
		}

		if (newSupervisor != null)
		{
			// FR.16.9: the worker rules, with the new supervisor standing as the caller, against the model the session will run on.
			var effective = given ?? ResolveMovedSessionModel(target);
			if (effective != null && _policy is not null)
				ThrowIfRefused(await _policy.CheckWorkerModelAsync(newSupervisor, effective, CancellationToken.None));
			else
				EnforceMovedSessionTier(newSupervisor, effective);

			// FR.16.2: the caller's own tier must also cover a model it gives.
			if (given != null)
				EnforceModelTier(callerNode, given);
		}
		else if (given != null)
		{
			// FR.16.6: to the top level the caller's tier covers it, as for create_session; no reach check.
			EnforceModelTier(callerNode, given, Constants.CreateSession.TierViolationFormat);
		}

		return given;
	}

	/// <summary>The tier rule against the new supervisor for a session whose model is the default of no flag (tier <c>DefaultModelTier</c>), or without a policy.</summary>
	private void EnforceMovedSessionTier(SessionNodeModel supervisor, string? effectiveModel)
	{
		if (effectiveModel != null)
		{
			EnforceModelTier(supervisor, effectiveModel);
			return;
		}

		var supervisorModel = GetCallerEffectiveModel(supervisor);
		var supervisorTier  = TierOf(supervisorModel);
		// FR.16.4 / FR.16.10: a session with no resolvable model ("default", no GPT default) runs at DefaultModelTier, so it is checked as such.
		var sessionTier     = TierOf(null);
		if (supervisorTier < sessionTier)
			throw new McpToolException(string.Format(Constants.Agent.TierViolationSpawnFormat,
				TierName(supervisorTier), TierName(sessionTier), supervisorModel ?? Constants.Remote.DefaultOptionId, Constants.Remote.DefaultOptionId));
	}

	/// <summary>The model a turn of the session runs on now (FR.12.35, <c>default</c> resolved as FR.16.10 does); null when it has none.</summary>
	private string? ResolveMovedSessionModel(SessionNodeModel session)
	{
		var model = _modelSettings.ResolveTurn(session, null).ModelId;
		return string.IsNullOrEmpty(model) || string.Equals(model, Constants.Remote.DefaultOptionId, StringComparison.OrdinalIgnoreCase) ? null : model;
	}

	/// <summary>Applies the move while holding the session's turn lock, taken with no wait. Null when a turn is running or queued (the lock is held).</summary>
	private ReparentResultModel? TryApplyMoveUnderTurnLock(SessionNodeModel target, SessionNodeModel? newSupervisor, string? modelChange)
	{
		if (_registry.IsSessionRunning(target.NodeId))
			return null;

		var turnLock = _turnService.Value.GetTurnLock(target.NodeId);
		if (!turnLock.Wait(0))
			return null;

		try
		{
			// A turn that started between the two checks has set the running flag by now.
			if (_registry.IsSessionRunning(target.NodeId))
				return null;

			return _registry.ReparentSession(target, newSupervisor, modelChange);
		}
		finally
		{
			turnLock.Release();
		}
	}

	/// <summary>The SYSTEM entries of FR.15.24: in the moved session, and in the new and old supervisors when they are not the caller.</summary>
	private void WriteMoveEntries(SessionNodeModel caller, SessionNodeModel target, string targetName, SessionNodeModel? newSupervisor, SessionNodeModel? oldSupervisor, string? modelChange)
	{
		var index      = new SessionListIndex(_registry.SnapshotSessionsForListing());
		var callerName = _text.FormatName(caller.Name);
		var movedShort = index.GetShortId(target.NodeId);

		var entry = newSupervisor == null
			? string.Format(Constants.MoveSession.EntryTopFormat, callerName)
			: string.Format(Constants.MoveSession.EntryWorkerFormat, _text.FormatName(newSupervisor.Name), index.GetShortId(newSupervisor.NodeId), callerName);
		if (modelChange != null)
			entry += string.Format(Constants.MoveSession.EntryModelFormat, modelChange);
		_fileService.AppendMessage(target.FileName, Constants.SessionFile.RoleSystem, entry);

		if (newSupervisor != null && !SameNode(newSupervisor, caller))
			_fileService.AppendMessage(newSupervisor.FileName, Constants.SessionFile.RoleSystem,
				string.Format(Constants.MoveSession.EntryNewSupervisorFormat, targetName, movedShort, callerName));

		if (oldSupervisor != null && !SameNode(oldSupervisor, caller) && !SameNode(oldSupervisor, newSupervisor))
			_fileService.AppendMessage(oldSupervisor.FileName, Constants.SessionFile.RoleSystem,
				string.Format(Constants.MoveSession.EntryOldSupervisorFormat, targetName, movedShort, callerName));
	}

	private static bool SameNode(SessionNodeModel a, SessionNodeModel? b) =>
		b != null && string.Equals(a.NodeId, b.NodeId, StringComparison.OrdinalIgnoreCase);

	private static JsonNode MoveSessionSchema() => JsonNode.Parse("""
		{
			"type": "object",
			"properties": {
				"nodeId": { "type": "string", "description": "The session to move. A full NodeId or a unique prefix of at least 6 characters is accepted. It must have no workers, no running or queued turn, and (to become a worker) no open Focus items." },
				"under":  { "type": "string", "description": "A session id: the moved session becomes that session's worker. Or the word 'top': it becomes a top-level session." },
				"model":  { "type": "string", "description": "Optional model ID for the moved session (not 'default'). Worker rules apply against the new supervisor; it cannot cross between the GPT and the Claude engine." }
			},
			"required": ["nodeId", "under"]
		}
		""")!;
}
