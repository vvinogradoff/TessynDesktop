using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.ViewModels.Settings;

/// <summary>
/// The "After a restart" section of Settings > General (FR.36.7): resume interrupted turns, the maximum age in hours (1 to 720) and the attempts per turn (1 to 5).
/// Like <see cref="OrchestrationSectionViewModel"/> it is an editor of the window's Save in its own right, so the close guard (FR.4.7) names <c>After a restart</c>,
/// but its values travel in the <c>general</c> section: <see cref="GeneralSectionViewModel"/> loads them into it and puts its patch members into the one patch it sends.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class ResumeSectionViewModel : SettingsSectionViewModel, ISettingsEditor
{
	private readonly GeneralSectionViewModel _general;

	/// <summary>What the daemon last answered; null before the first load.</summary>
	private (bool Enabled, int MaxAgeHours, int MaxAttempts)? _snapshot;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasChanges))]
	private bool _enabled = Constants.Resume.DefaultEnabled;

	/// <summary>The maximum age as typed; checked when the edit is read (<see cref="Current"/>).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasChanges))]
	private string _maxAgeHoursText = Constants.Resume.DefaultMaxAgeHours.ToString(CultureInfo.InvariantCulture);

	/// <summary>The attempts per turn as typed; checked when the edit is read (<see cref="Current"/>).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasChanges))]
	private string _maxAttemptsText = Constants.Resume.DefaultMaxAttempts.ToString(CultureInfo.InvariantCulture);

	public ResumeSectionViewModel(GeneralSectionViewModel general) => _general = general;

	public override string Title => Constants.Resume.SectionTitle;

	/// <summary>True when an entry differs from what was loaded; an entry that is not a valid number counts as a change (the guard names the section, Save says what is wrong).</summary>
	public bool HasChanges
	{
		get
		{
			if (_snapshot is not { } snapshot)
				return false;

			try
			{
				return Current() != snapshot;
			}
			catch (SettingsInputException)
			{
				return true;
			}
		}
	}

	/// <summary>The entries as values. Throws <see cref="SettingsInputException"/> for a number that is not a whole number or out of its range.</summary>
	internal (bool Enabled, int MaxAgeHours, int MaxAttempts) Current() =>
		(Enabled,
			ParseInRange(MaxAgeHoursText, Constants.Resume.MaxAgeFieldName, Constants.Resume.MinMaxAgeHours, Constants.Resume.MaxMaxAgeHours),
			ParseInRange(MaxAttemptsText, Constants.Resume.AttemptsFieldName, Constants.Resume.MinMaxAttempts, Constants.Resume.MaxMaxAttempts));

	internal void ReadFrom(GeneralSettingsDto values)
	{
		_snapshot = (values.ResumeInterruptedTurns, values.ResumeMaxAgeHours, values.ResumeMaxAttempts);
		Set(_snapshot.Value);
		OnPropertyChanged(nameof(HasChanges));
	}

	/// <summary>The patch members for the edits: only those that differ from the snapshot; all null when unchanged.</summary>
	internal (bool? Enabled, int? MaxAgeHours, int? MaxAttempts) BuildPatch()
	{
		if (_snapshot is not { } snapshot)
			return (null, null, null);

		var now = Current();
		return (now.Enabled != snapshot.Enabled ? now.Enabled : null,
			now.MaxAgeHours != snapshot.MaxAgeHours ? now.MaxAgeHours : null,
			now.MaxAttempts != snapshot.MaxAttempts ? now.MaxAttempts : null);
	}

	internal void ApplyEdits(GeneralSettingsPatch edits)
	{
		if (edits.ResumeInterruptedTurns is { } enabled)
			Enabled = enabled;
		if (edits.ResumeMaxAgeHours is { } hours)
			MaxAgeHoursText = hours.ToString(CultureInfo.InvariantCulture);
		if (edits.ResumeMaxAttempts is { } attempts)
			MaxAttemptsText = attempts.ToString(CultureInfo.InvariantCulture);
	}

	public Task<bool> SaveAsync() => _general.SaveAsync();

	Task ISettingsEditor.ReloadAsync() => _general.ReloadAsync();

	private void Set((bool Enabled, int MaxAgeHours, int MaxAttempts) values)
	{
		Enabled = values.Enabled;
		MaxAgeHoursText = values.MaxAgeHours.ToString(CultureInfo.InvariantCulture);
		MaxAttemptsText = values.MaxAttempts.ToString(CultureInfo.InvariantCulture);
	}

	private static int ParseInRange(string text, string name, int min, int max)
	{
		if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value))
			throw new SettingsInputException(string.Format(Constants.Settings.NotAnInteger, name));

		if (value < min || value > max)
			throw new SettingsInputException(string.Format(Constants.Settings.OutOfRange, name, min, max));

		return value;
	}
}
