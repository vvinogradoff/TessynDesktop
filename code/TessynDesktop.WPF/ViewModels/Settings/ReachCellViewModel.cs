using CommunityToolkit.Mvvm.ComponentModel;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.ViewModels.Settings;

/// <summary>One check box of the reach grid (FR.16.16): whether sessions on <see cref="Caller"/> may start <see cref="Target"/> models.</summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class ReachCellViewModel : ObservableObject
{
	[ObservableProperty]
	private bool _isChecked;

	public ReachCellViewModel(ReachCallerDto caller, string callerLabel, ReachTargetDto target, string targetLabel)
	{
		Caller = caller;
		Target = target;
		IsAlways = Constants.OrchestrationReach.AlwaysCell(caller) == target;
		IsNotApplicable = Constants.OrchestrationReach.IsNotApplicable(caller, target);
		AutomationName = string.Format(Constants.OrchestrationReach.CellNameFormat, callerLabel, targetLabel);
		_isChecked = IsAlways;
	}

	public ReachCallerDto Caller { get; }

	public ReachTargetDto Target { get; }

	/// <summary>The session's own domain: checked and disabled.</summary>
	public bool IsAlways { get; }

	/// <summary>Empty and disabled: only an API session has an endpoint.</summary>
	public bool IsNotApplicable { get; }

	public bool IsEditable => !IsAlways && !IsNotApplicable;

	public bool IsShown => !IsNotApplicable;

	public string AutomationName { get; }
}
