using System.Collections.Generic;

namespace TessynDesktop.Models.Remote;

/// <summary>One row of the reach table (FR.16.8, FR.16.16): the domains a session of kind <paramref name="Caller"/> may start workers on.</summary>
/// <param name="Caller">The session's own domain.</param>
/// <param name="Targets">The ticked columns, in column order. The "always" cell is always in; the "n/a" cells never are.</param>
/// <remarks>Created by Claude</remarks>
public sealed record OrchestrationReachRowDto(ReachCallerDto Caller, IReadOnlyList<ReachTargetDto> Targets);
