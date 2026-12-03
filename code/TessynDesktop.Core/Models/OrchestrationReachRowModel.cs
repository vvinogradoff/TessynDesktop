using System.Collections.Generic;

namespace TessynDesktop.Models;

/// <summary>One row of the reach table (FR.16.8): the domains a session of kind <see cref="Caller"/> may start workers on.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class OrchestrationReachRowModel
{
	public ModelDomainKind Caller { get; set; }

	public List<ReachTarget> Targets { get; set; } = [];
}
