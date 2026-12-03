using System;
using System.Collections.Generic;
using TessynDesktop.Models;

namespace TessynDesktop;

/// <remarks>Created by Claude</remarks>
public static partial class Constants
{
	/// <summary>Model domains, the reach table and the texts shown to sessions (FR.16.7 to FR.16.15). The texts are ASCII, word for word as in FR.16.</summary>
	public static class Orchestration
	{
		/// <summary>FR.16.11: at most this many models in a roster excerpt, then the "more" line.</summary>
		public const int RosterExcerptMax = 12;

		/// <summary>FR.16.11: separator between the entries of a roster excerpt.</summary>
		public const string RosterSeparator = ", ";

		/// <summary>FR.16.12: written in place of the local model ids when there are none.</summary>
		public const string NoLocalModels = "none";

		/// <summary>FR.16.7 labels. <see cref="LabelApiFormat"/> takes {0} host, {1} key name.</summary>
		public const string LabelClaude    = "Claude (Anthropic)";
		public const string LabelGpt       = "GPT (ChatGPT plan)";
		public const string LabelLocal     = "Local (Ollama)";
		public const string LabelApiFormat = "API: {0}, key '{1}'";

		/// <summary>Label of the API domain without an endpoint (a settings column, a "you may also start" line).</summary>
		public const string LabelApiAny = "API";

		/// <summary>FR.16.7 log keys. <see cref="LogKeyApiFormat"/> takes {0} host, {1} key name.</summary>
		public const string LogKeyClaude    = "claude";
		public const string LogKeyGpt       = "gpt";
		public const string LogKeyLocal     = "local";
		public const string LogKeyApiFormat = "api:{0}#{1}";

		/// <summary>Log key of an <c>api:</c> id the registry does not know.</summary>
		public const string LogKeyApiUnregistered = "api:unregistered";

		/// <summary>FR.16.15 tier role names, by tier 4 down to 0.</summary>
		public const string RoleMastermind   = "mastermind";
		public const string RoleOrchestrator = "orchestrator";
		public const string RoleWorker       = "worker";
		public const string RoleLightWorker  = "light worker";
		public const string RoleSimplest     = "simplest tasks";

		/// <summary>The role name of a tier (FR.16.15).</summary>
		public static string RoleOf(int tier) => tier switch
		{
			>= 4 => RoleMastermind,
			3    => RoleOrchestrator,
			2    => RoleWorker,
			1    => RoleLightWorker,
			_    => RoleSimplest,
		};

		/// <summary>
		/// FR.16.8 defaults, one row per caller domain in <see cref="ModelDomainKind"/> order. The "always" cell of each row
		/// (<see cref="AlwaysCell"/>) is included; the "n/a" cells (<see cref="IsNotApplicable"/>) are not.
		/// </summary>
		public static readonly IReadOnlyList<(ModelDomainKind Caller, ReachTarget[] Targets)> DefaultReach =
		[
			(ModelDomainKind.Claude, [ReachTarget.Claude, ReachTarget.ApiOtherEndpoints, ReachTarget.Local]),
			(ModelDomainKind.Gpt,    [ReachTarget.Gpt, ReachTarget.Local]),
			(ModelDomainKind.Api,    [ReachTarget.ApiSameEndpoint, ReachTarget.Local]),
			(ModelDomainKind.Local,  [ReachTarget.Local]),
		];

		/// <summary>FR.16.8: the cell a session may always use (its own domain), which cannot be turned off (S4).</summary>
		public static ReachTarget AlwaysCell(ModelDomainKind caller) => caller switch
		{
			ModelDomainKind.Claude => ReachTarget.Claude,
			ModelDomainKind.Gpt    => ReachTarget.Gpt,
			ModelDomainKind.Api    => ReachTarget.ApiSameEndpoint,
			ModelDomainKind.Local  => ReachTarget.Local,
			_                      => throw new ArgumentOutOfRangeException(nameof(caller), caller, null),
		};

		/// <summary>FR.16.8: only an API session has an endpoint, so "API, same endpoint" is n/a for every other caller.</summary>
		public static bool IsNotApplicable(ModelDomainKind caller, ReachTarget target) =>
			target == ReachTarget.ApiSameEndpoint && caller != ModelDomainKind.Api;

		/// <summary>FR.16.11: {0} the roster excerpt.</summary>
		public const string ModelRequiredFormat = "A worker needs a model. Pick one with list_models. You may use: {0}.";

		/// <summary>FR.16.12: {0} model id, {1} Ollama base URL, {2} the local model ids or <see cref="NoLocalModels"/>.</summary>
		public const string LocalUnavailableFormat = "Local model '{0}' is not available: Ollama does not answer at {1}, or the model is not pulled. Local models now: {2}.";

		/// <summary>FR.16.12 (FR.33.21): {0} model id. Local models run through the Claude CLI.</summary>
		public const string LocalNeedsClaudeFormat = "Local model '{0}' is not available: local models run through Claude Code, which is not installed.";

		/// <summary>FR.16.13: {0} caller model, {1} caller domain label, {2} requested id, {3} its domain label, {4} the roster excerpt.</summary>
		public const string DomainRefusalFormat = "Not allowed: a session on '{0}' ({1}) may not start '{2}' ({3}). The reach table in Settings > General > Orchestration decides which providers a session's workers may use. You may use: {4}. If only another provider's model can do the task, ask the user to decide and to name the model.";

		/// <summary>FR.16.13: {0} requested id, {1} the roster excerpt.</summary>
		public const string UnknownModelFormat = "Unknown model '{0}'. You may use: {1}.";

		/// <summary>FR.16.11: one roster entry; {0} id, {1} tier, {2} role.</summary>
		public const string RosterEntryFormat = "{0} (tier {1}, {2})";

		/// <summary>FR.16.11: the tail of a cut roster; {0} the number of models left out.</summary>
		public const string RosterMoreFormat = "(+{0} more: list_models)";

		/// <summary>FR.16.14 line 1: {0} model id, {1} display name, {2} domain label, {3} tier, {4} role.</summary>
		public const string ListYouFormat = "You: {0} ({1}), {2}, tier {3} ({4}).";

		/// <summary>FR.16.14 line 1 when the caller has no model of its own (it runs on <c>default</c>): {0} domain label, {1} tier, {2} role.</summary>
		public const string ListYouDefaultFormat = "You: default, {0}, tier {1} ({2}).";

		/// <summary>FR.16.14 table header and separator.</summary>
		public const string ListTableHeader    = "| Model | Name | Provider | Tier and role | Notes |";
		public const string ListTableSeparator = "|---|---|---|---|---|";

		/// <summary>FR.16.14 table row: {0} id, {1} name, {2} domain label, {3} tier, {4} role, {5} notes.</summary>
		public const string ListRowFormat = "| {0} | {1} | {2} | {3} {4} | {5} |";

		/// <summary>FR.16.14 line 3: {0} the number of local models, {1} seconds since the last discovery.</summary>
		public const string ListOllamaRunningFormat = "Ollama: running, {0} models (checked {1} s ago).";

		/// <summary>FR.16.14 line 3: {0} Ollama base URL.</summary>
		public const string ListOllamaDownFormat = "Ollama: not answering at {0}.";

		/// <summary>FR.16.14 line 3 when Claude Code is not installed (FR.16.12); Ollama is not read.</summary>
		public const string ListLocalNeedsClaude = "Local models: not available, because Claude Code is not installed.";

		/// <summary>FR.16.14 line 4: {0} the labels of the other domains, joined by <see cref="ListLabelSeparator"/>.</summary>
		public const string ListAlsoFormat = "You may also start {0} models when the user names the exact model for the task (list_models all=true lists them).";

		/// <summary>FR.16.14 line 4 when the reach table allows no other domain.</summary>
		public const string ListNoOthers = "Other providers: none allowed for you.";

		/// <summary>Separator between the labels in <see cref="ListAlsoFormat"/>.</summary>
		public const string ListLabelSeparator = ", ";

		/// <summary>FR.16.14 notes, joined by <see cref="NoteSeparator"/>; a GPT/API note is the context window then the flags.</summary>
		public const string NoteSeparator      = ", ";
		public const string NoteFree           = "free";
		public const string NoteTools          = "tools";
		public const string NoteNoTools        = "no tools: put everything in the prompt";
		public const string NoteVision         = "vision";
		public const string NoteReasoning      = "reasoning";
		public const string NoteContextFormat  = "{0} context";
		public const string NoteBillsFormat    = "bills your {0} key '{1}'";

		/// <summary>FR.16.14: an API or GPT note block is "<c>context, vision, reasoning</c>" and then "<c>; bills ...</c>" for API models.</summary>
		public const string NoteBillsJoin = "; ";

		/// <summary>FR.16.14: the cmx tool <c>list_models</c>, its exact description and its optional argument.</summary>
		public const string ListModelsToolName = "list_models";

		public const string ListModelsToolDescription = "List the models you may give your workers, with their tier and role. Your own provider's models and local models come first; all=true adds the models of other providers you may start - use those only when the user named one.";

		public const string ListModelsAllDescription = "true: also list the models of the other providers the reach table lets you start. Default false.";

		/// <summary>FR.16.15: the <c>model</c> parameter of <c>spawn_session</c>, <c>orchestrate_parallel</c> and <c>orchestrate_pipeline</c>.</summary>
		public const string WorkerModelParamDescription = "Required. A model id from list_models; checked against your provider and tier (FR.16).";
	}
}
