using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.ViewModels.Settings;

/// <summary>One row of the reach grid (FR.16.16): the sessions of one provider and the five cells of what their workers may start.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ReachRowViewModel
{
	public ReachRowViewModel(ReachCallerDto caller, string label)
	{
		Caller = caller;
		Label = label;
		Cells = [.. Constants.OrchestrationReach.Columns.Select(c => new ReachCellViewModel(caller, label, c.Target, c.Label))];
	}

	public ReachCallerDto Caller { get; }

	public string Label { get; }

	public IReadOnlyList<ReachCellViewModel> Cells { get; }

	/// <summary>The ticked cells in column order.</summary>
	public List<ReachTargetDto> Ticked() => [.. Cells.Where(c => c.IsChecked).Select(c => c.Target)];

	public void Set(IEnumerable<ReachTargetDto> targets)
	{
		var set = targets.ToHashSet();
		foreach (var cell in Cells)
			cell.IsChecked = cell.IsAlways || (!cell.IsNotApplicable && set.Contains(cell.Target));
	}
}
