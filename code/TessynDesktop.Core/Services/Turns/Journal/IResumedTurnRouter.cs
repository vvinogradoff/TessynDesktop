using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// Routes the result of a resumed turn (FR.36.5): a worker's result goes to its supervisor as a mailbox delivery (with the detail cap of a
/// <c>brief</c> record), and a pipeline item's remaining stages run. The recovery service calls it after each resumed turn.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface IResumedTurnRouter
{
	/// <summary>Routes <paramref name="result"/> of the resumed turn of <paramref name="original"/> (the interrupted turn's record, with its origin).</summary>
	Task OnResumedTurnCompletedAsync(TurnJournalRecordModel original, TurnResultModel result, CancellationToken ct);
}
