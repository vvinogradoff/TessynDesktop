using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.WPF.State;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels.Settings;

namespace TessynDesktop.WPF.Tests;

/// <summary>The Typing focus tab (FR.6.26.8; TC.DS.85): both switches default on, Save stores them, a new store over the same state reads them back.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class FocusGuardSectionViewModelTests
{
	private readonly MemoryClientState _state = new();

	private ClientSettingsStore NewStore() => new(_state, NullLogger<ClientSettingsStore>.Instance);

	[Fact]
	public void BothSwitches_AreOnByDefault()
	{
		var section = new FocusGuardSectionViewModel(NewStore());

		Assert.True(section.KeepTypingFocus);
		Assert.True(section.HoldKeys);
		Assert.False(section.HasChanges);
		Assert.Equal("Typing focus", section.Title);
	}

	[Fact]
	public async Task Save_StoresBothSwitches_AndTheySurviveARestart()
	{
		var section = new FocusGuardSectionViewModel(NewStore());
		section.HoldKeys = false;
		Assert.True(section.HasChanges);

		Assert.True(await section.SaveAsync());
		Assert.False(section.HasChanges);
		Assert.Equal(Constants.Settings.Saved, section.StatusText);

		section.KeepTypingFocus = false;
		await section.SaveAsync();

		var restarted = new FocusGuardSectionViewModel(NewStore());
		Assert.False(restarted.KeepTypingFocus);
		Assert.False(restarted.HoldKeys);
		var stored = NewStore().Get<FocusGuardSettings>();
		Assert.False(stored.KeepTypingFocus);
		Assert.False(stored.HoldKeys);
	}

	[Fact]
	public async Task Reload_DropsTheEdits()
	{
		var section = new FocusGuardSectionViewModel(NewStore());
		section.KeepTypingFocus = false;

		await section.ReloadAsync();

		Assert.True(section.KeepTypingFocus);
		Assert.False(section.HasChanges);
	}
}
