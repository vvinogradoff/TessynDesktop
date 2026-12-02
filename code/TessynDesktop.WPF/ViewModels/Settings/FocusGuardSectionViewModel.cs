using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TessynDesktop.WPF.State;

namespace TessynDesktop.WPF.ViewModels.Settings;

/// <summary>
/// The Typing focus tab (FR.6.26.8): "Keep the typing focus in Tessyn" and, under it, "Hold keys typed during a takeover" (client settings section <c>focusGuard</c>,
/// both on by default). The second is enabled only while the first is on. Saved with the window's Save button; the guard follows the saved values at once.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class FocusGuardSectionViewModel : SettingsSectionViewModel, ISettingsEditor
{
	private readonly IClientSettingsStore _store;

	[ObservableProperty]
	private bool _keepTypingFocus;

	[ObservableProperty]
	private bool _holdKeys;

	public FocusGuardSectionViewModel(IClientSettingsStore store)
	{
		_store = store;
		Read();
	}

	public override string Title => Constants.Settings.FocusGuardTitle;

	public string KeepTypingFocusHint => Constants.Settings.KeepTypingFocusHint;

	public string HoldKeysHint => Constants.Settings.HoldKeysHint;

	public bool HasChanges
	{
		get
		{
			var saved = _store.Get<FocusGuardSettings>();
			return KeepTypingFocus != saved.KeepTypingFocus || HoldKeys != saved.HoldKeys;
		}
	}

	public Task<bool> SaveAsync()
	{
		ClearMessages();
		var keep = KeepTypingFocus;
		var hold = HoldKeys;
		_store.Update<FocusGuardSettings>(s =>
		{
			s.KeepTypingFocus = keep;
			s.HoldKeys = hold;
		});
		StatusText = Constants.Settings.Saved;
		return Task.FromResult(true);
	}

	[RelayCommand]
	public Task ReloadAsync()
	{
		ClearMessages();
		Read();
		return Task.CompletedTask;
	}

	private void Read()
	{
		var saved = _store.Get<FocusGuardSettings>();
		KeepTypingFocus = saved.KeepTypingFocus;
		HoldKeys = saved.HoldKeys;
	}
}
