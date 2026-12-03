using System.Collections.Generic;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>The reach table (FR.16.8): which model domains a session's workers may use.</summary>
/// <remarks>Created by Claude</remarks>
public interface IOrchestrationReachTable
{
	/// <summary>
	/// Always 4 rows, one per <see cref="ModelDomainKind"/>: the "always" cells on, the "n/a" cells dropped, a missing row filled with its
	/// defaults, duplicates ignored (the first row of a caller wins).
	/// </summary>
	IReadOnlyList<OrchestrationReachRowModel> Normalise(IEnumerable<OrchestrationReachRowModel>? rows);

	/// <summary>The stored table, normalised on every call (no cache: an edit applies from the next tool call).</summary>
	IReadOnlyList<OrchestrationReachRowModel> Current();

	/// <summary>True when the rows equal the defaults after normalising; null rows are the defaults.</summary>
	bool AreDefaults(IEnumerable<OrchestrationReachRowModel>? rows);

	/// <summary>Whether a session on <paramref name="caller"/> may start a worker on <paramref name="target"/>.</summary>
	bool Allows(ModelDomain caller, ModelDomain target);
}
