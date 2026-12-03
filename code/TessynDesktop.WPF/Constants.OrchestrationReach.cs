using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF;

/// <summary>Texts, names and defaults of the Orchestration section of Settings > General (FR.16.16).</summary>
/// <remarks>Created by Claude</remarks>
public static partial class Constants
{
	public static class OrchestrationReach
	{
		public const string SectionTitle = "Orchestration";
		public const string Caption = "Which models a session's workers may start, by the session's own provider. The tier rule applies too.";
		public const string GridName = "Orchestration reach";
		public const string ResetName = "Reset orchestration reach";
		public const string ResetLabel = "Reset to defaults";

		/// <summary>{0} the row label, {1} the column label: <c>GPT sessions may start Local models</c>.</summary>
		public const string CellNameFormat = "{0} sessions may start {1} models";

		/// <summary>The rows, top to bottom (the callers).</summary>
		public static readonly IReadOnlyList<(ReachCallerDto Caller, string Label)> Rows =
		[
			(ReachCallerDto.Claude, "Claude"),
			(ReachCallerDto.Gpt, "GPT"),
			(ReachCallerDto.Api, "API"),
			(ReachCallerDto.Local, "Local"),
		];

		/// <summary>The columns, left to right (the targets).</summary>
		public static readonly IReadOnlyList<(ReachTargetDto Target, string Label)> Columns =
		[
			(ReachTargetDto.Claude, "Claude"),
			(ReachTargetDto.Gpt, "GPT"),
			(ReachTargetDto.ApiSameEndpoint, "API same endpoint"),
			(ReachTargetDto.ApiOtherEndpoints, "API other endpoints"),
			(ReachTargetDto.Local, "Local"),
		];

		/// <summary>The "always" cell of a row: a session may always start its own domain (FR.16.8).</summary>
		public static ReachTargetDto AlwaysCell(ReachCallerDto caller) => caller switch
		{
			ReachCallerDto.Claude => ReachTargetDto.Claude,
			ReachCallerDto.Gpt => ReachTargetDto.Gpt,
			ReachCallerDto.Api => ReachTargetDto.ApiSameEndpoint,
			_ => ReachTargetDto.Local,
		};

		/// <summary>The "n/a" cells: only an API session has an endpoint (FR.16.8).</summary>
		public static bool IsNotApplicable(ReachCallerDto caller, ReachTargetDto target) =>
			target == ReachTargetDto.ApiSameEndpoint && caller != ReachCallerDto.Api;

		/// <summary>The defaults of FR.16.8 (the daemon holds the normative copy), "always" cells included.</summary>
		public static readonly IReadOnlyList<OrchestrationReachRowDto> Defaults =
		[
			new(ReachCallerDto.Claude, [ReachTargetDto.Claude, ReachTargetDto.ApiOtherEndpoints, ReachTargetDto.Local]),
			new(ReachCallerDto.Gpt, [ReachTargetDto.Gpt, ReachTargetDto.Local]),
			new(ReachCallerDto.Api, [ReachTargetDto.ApiSameEndpoint, ReachTargetDto.Local]),
			new(ReachCallerDto.Local, [ReachTargetDto.Local]),
		];
	}
}
