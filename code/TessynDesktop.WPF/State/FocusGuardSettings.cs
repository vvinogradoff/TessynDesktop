namespace TessynDesktop.WPF.State;

/// <summary>The Focus guard's two switches (settings section <c>focusGuard</c>, FR.6.26.8); both on by default.</summary>
/// <remarks>Created by Claude</remarks>
[ClientSettingsSection(Constants.SettingsSections.FocusGuard)]
public sealed class FocusGuardSettings
{
	/// <summary>"Keep the typing focus in Tessyn": layers 1 and 2 (the foreground lock and the take-back).</summary>
	public bool KeepTypingFocus { get; set; } = Constants.Defaults.KeepTypingFocus;

	/// <summary>"Hold keys typed during a takeover": layer 3; only counts while <see cref="KeepTypingFocus"/> is on.</summary>
	public bool HoldKeys { get; set; } = Constants.Defaults.HoldKeysDuringTakeover;
}
