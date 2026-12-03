using CommunityToolkit.Mvvm.Input;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.ViewModels.Settings;

/// <summary>
/// The Orchestration section of Settings > General (FR.16.16): the reach table as a grid of check boxes (4 session providers by 5 targets). It is an
/// editor of the window's Save in its own right, so the close guard (FR.4.7) names <c>Orchestration</c>, but its values travel in the <c>general</c>
/// section: <see cref="GeneralSectionViewModel"/> loads them into it and puts its patch members into the one patch it sends (one version, one change event).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class OrchestrationSectionViewModel : SettingsSectionViewModel, ISettingsEditor
{
	private readonly GeneralSectionViewModel _general;

	/// <summary>The table the daemon last answered, normalised; null before the first load.</summary>
	private IReadOnlyList<OrchestrationReachRowDto>? _snapshot;

	public OrchestrationSectionViewModel(GeneralSectionViewModel general)
	{
		_general = general;
		Rows = [.. Constants.OrchestrationReach.Rows.Select(r => new ReachRowViewModel(r.Caller, r.Label))];
		foreach (var cell in Rows.SelectMany(r => r.Cells))
			cell.PropertyChanged += (_, _) => OnPropertyChanged(nameof(HasChanges));
		Set(Constants.OrchestrationReach.Defaults);
	}

	public override string Title => Constants.OrchestrationReach.SectionTitle;

	public IReadOnlyList<ReachRowViewModel> Rows { get; }

	public IReadOnlyList<string> ColumnLabels { get; } = [.. Constants.OrchestrationReach.Columns.Select(c => c.Label)];

	/// <summary>True when the grid differs from what was loaded.</summary>
	public bool HasChanges => _snapshot != null && !SameRows(Current(), _snapshot);

	/// <summary>The grid as rows, in the caller order of the wire.</summary>
	public IReadOnlyList<OrchestrationReachRowDto> Current() => [.. Rows.Select(r => new OrchestrationReachRowDto(r.Caller, r.Ticked()))];

	internal void ReadFrom(GeneralSettingsDto values)
	{
		_snapshot = Normalised(values.OrchestrationReach);
		Set(_snapshot);
		OnPropertyChanged(nameof(HasChanges));
	}

	/// <summary>The patch members for the edits: nothing when unchanged, a reset when the grid shows the defaults, else the whole table.</summary>
	internal (IReadOnlyList<OrchestrationReachRowDto>? Rows, bool? Reset) BuildPatch()
	{
		if (!HasChanges)
			return (null, null);

		var current = Current();
		return SameRows(current, Constants.OrchestrationReach.Defaults) ? (null, true) : (current, null);
	}

	internal void ApplyEdits(GeneralSettingsPatch edits)
	{
		if (edits.ResetOrchestrationReach == true)
			Set(Constants.OrchestrationReach.Defaults);
		else if (edits.OrchestrationReach != null)
			Set(Normalised(edits.OrchestrationReach));
	}

	public Task<bool> SaveAsync() => _general.SaveAsync();

	Task ISettingsEditor.ReloadAsync() => _general.ReloadAsync();

	/// <summary>Reset to defaults: the grid shows the table of FR.16.8; Save sends <c>resetOrchestrationReach</c> (the stored table is dropped).</summary>
	[RelayCommand]
	private void Reset() => Set(Constants.OrchestrationReach.Defaults);

	private void Set(IReadOnlyList<OrchestrationReachRowDto> table)
	{
		foreach (var row in Rows)
			row.Set(table.First(t => t.Caller == row.Caller).Targets);
	}

	/// <summary>
	/// The rows as the daemon holds them: always 4, a missing row (an older daemon sends none) is its default, the "always" cell is on, the "n/a" cells are off.
	/// </summary>
	private static List<OrchestrationReachRowDto> Normalised(IReadOnlyList<OrchestrationReachRowDto>? rows) =>
	[
		.. Constants.OrchestrationReach.Rows.Select(r =>
		{
			var targets = rows?.FirstOrDefault(x => x.Caller == r.Caller)?.Targets
				?? Constants.OrchestrationReach.Defaults.First(d => d.Caller == r.Caller).Targets;
			return new OrchestrationReachRowDto(r.Caller, [.. Constants.OrchestrationReach.Columns
				.Select(c => c.Target)
				.Where(t => t == Constants.OrchestrationReach.AlwaysCell(r.Caller)
					|| (targets.Contains(t) && !Constants.OrchestrationReach.IsNotApplicable(r.Caller, t)))]);
		}),
	];

	private static bool SameRows(IReadOnlyList<OrchestrationReachRowDto> a, IReadOnlyList<OrchestrationReachRowDto> b) =>
		a.Count == b.Count && a.All(r => b.FirstOrDefault(x => x.Caller == r.Caller) is { } other && other.Targets.SequenceEqual(r.Targets));
}
