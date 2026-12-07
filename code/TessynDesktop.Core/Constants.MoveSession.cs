namespace TessynDesktop;

public static partial class Constants
{
	/// <summary>The <c>move_session</c> tool (FR.15.24): an orchestration-level session re-parents a session that has no workers.</summary>
	public static class MoveSession
	{
		public const string ToolName = "move_session";

		/// <summary>The lowest tier of a caller: orchestration level (FR.15.24).</summary>
		public const int MinCallerTier = 3;

		/// <summary>The <c>under</c> word that moves a session to the top level; case-insensitive.</summary>
		public const string TopWord = "top";

		public const string ToolDescription =
			"Move a session that has no workers of its own: under another session (it becomes that session's worker), or to the top level with under=\"top\". " +
			"Use it to adopt an existing session as a worker, or to hand a worker over to the user as a top-level session. " +
			"model= optionally changes its model in the same step (worker rules apply against the new supervisor). " +
			"Only for top-level sessions on an orchestration-level model.";

		public const string WorkerCallerText = "move_session is for top-level orchestrators: a worker reports to its supervisor instead.";

		/// <summary>Arg 0 = the caller's model, arg 1 = its tier.</summary>
		public const string CallerTierFormat = "move_session needs an orchestration-level model (tier 3 or higher). Your model: '{0}' (tier {1}).";

		public const string NodeIdRequiredText = "'nodeId' is required";
		public const string UnderRequiredText = "'under' is required";
		public const string SessionNotFoundText = "Session not found";
		public const string UnderNotFoundText = "Session for 'under' not found";
		public const string SelfText = "A session cannot move itself.";

		/// <summary>Arg 0 = name, arg 1 = the worker count.</summary>
		public const string HasWorkersFormat = "'{0}' has {1} worker(s); only a session without workers can be moved.";

		public const string UnderItselfText = "A session cannot be moved under itself.";

		/// <summary>Arg 0 = the limit, arg 1 = the depth of the session it goes under.</summary>
		public const string DepthLimitFormat = "Orchestration depth limit exceeded (max {0}). This session is at depth {1}.";

		/// <summary>Arg 0 = name, arg 1 = the open item count.</summary>
		public const string OpenFocusItemsFormat = "'{0}' has {1} open Focus item(s); they must be resolved before it becomes a worker.";

		public const string DefaultModelText = "A moved session needs a concrete model: 'default' is not accepted. Pick one with list_models.";

		/// <summary>Arg 0 = name, arg 1 = the engine the session runs on, arg 2 = the model given, arg 3 = that model's engine.</summary>
		public const string EngineCrossingFormat = "'{0}' runs on the {1} engine and cannot take '{2}', a {3} model: a conversation does not carry over between engines.";

		public const string GptEngineName = "GPT";
		public const string ClaudeEngineName = "Claude";

		/// <summary>Arg 0 = name.</summary>
		public const string BusyFormat = "'{0}' is busy; stop it or wait for its turn to finish.";

		/// <summary>Arg 0 = name, arg 1 = NodeId.</summary>
		public const string NothingChangedFormat = "'{0}' ({1}) is already there; nothing changed.";

		/// <summary>Arg 0 = name, arg 1 = NodeId, arg 2 = supervisor name, arg 3 = supervisor NodeId, arg 4 = depth.</summary>
		public const string ResultWorkerFormat = "Moved '{0}' ({1}): now a worker of '{2}' ({3}), depth {4}.";

		/// <summary>Arg 0 = name, arg 1 = NodeId.</summary>
		public const string ResultTopFormat = "Moved '{0}' ({1}): now a top-level session.";

		/// <summary>Arg 0 = model.</summary>
		public const string ResultModelFormat = " Model set to '{0}'.";

		public const string EntryPrefix = "[Moved]";

		/// <summary>Arg 0 = supervisor name, arg 1 = supervisor short id, arg 2 = caller name.</summary>
		public const string EntryWorkerFormat = "[Moved] now a worker of '{0}' ({1}), by '{2}'";

		/// <summary>Arg 0 = caller name.</summary>
		public const string EntryTopFormat = "[Moved] now a top-level session, by '{0}'";

		/// <summary>Arg 0 = model.</summary>
		public const string EntryModelFormat = "; model set to '{0}'";

		/// <summary>Arg 0 = moved name, arg 1 = moved short id, arg 2 = caller name.</summary>
		public const string EntryNewSupervisorFormat = "[Moved] '{0}' ({1}) is now your worker, by '{2}'";

		/// <summary>Arg 0 = moved name, arg 1 = moved short id, arg 2 = caller name.</summary>
		public const string EntryOldSupervisorFormat = "[Moved] '{0}' ({1}) is no longer your worker, by '{2}'";
	}
}
