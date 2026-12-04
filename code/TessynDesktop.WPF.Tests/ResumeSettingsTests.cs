using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.Models.Remote;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels.Settings;
using TessynDesktop.WPF.Views.Settings;

namespace TessynDesktop.WPF.Tests;

/// <summary>
/// FR.36.7 in Settings > General, the section "After a restart" (UC.RCV.11): TC.RCV.45 (the view model: ranges, <c>HasChanges</c>, Save, the close guard) and TC.RCV.46 (the
/// UI Automation names on real controls and the section being in Settings > General).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ResumeSettingsTests
{
	private readonly FakeTessynClient _client = new FakeTessynClient().AnnouncingSettings().WithSettingsValues();

	private async Task<GeneralSectionViewModel> LoadedAsync()
	{
		var general = new GeneralSectionViewModel(_client, NullLogger<GeneralSectionViewModel>.Instance);
		await general.InitializeAsync(RemoteProtocol.SettingsApi.Capability);
		return general;
	}

	private GeneralSettingsPatch SentPatch() => Assert.IsType<GeneralSettingsPatch>(Assert.Single(_client.SettingsUpdates).Patch);

	// ---- TC.RCV.45 ----

	[Fact]
	public async Task TheSection_LoadsTheDaemonValues_WithoutChanges()
	{
		_client.SettingsValues[RemoteProtocol.SettingsApi.GeneralSection] =
			((GeneralSettingsDto)_client.SettingsValues[RemoteProtocol.SettingsApi.GeneralSection]) with { ResumeInterruptedTurns = false, ResumeMaxAgeHours = 48, ResumeMaxAttempts = 3 };

		var general = await LoadedAsync();

		Assert.Equal("After a restart", general.Resume.Title);
		Assert.False(general.Resume.Enabled);
		Assert.Equal("48", general.Resume.MaxAgeHoursText);
		Assert.Equal("3", general.Resume.MaxAttemptsText);
		Assert.False(general.Resume.HasChanges);
		Assert.False(general.HasChanges);
	}

	[Fact]
	public async Task ADaemonThatSendsNoMembers_ShowsTheDefaults_WithoutChanges()
	{
		// A daemon from before FR.36 omits the members: the DTO defaults (on, 24 hours, 1 attempt) apply.
		var general = await LoadedAsync();

		Assert.True(general.Resume.Enabled);
		Assert.Equal("24", general.Resume.MaxAgeHoursText);
		Assert.Equal("1", general.Resume.MaxAttemptsText);
		Assert.False(general.Resume.HasChanges);
	}

	[Fact]
	public async Task AnEditSetsHasChanges_OfTheSection_AndNotOfGeneral()
	{
		var general = await LoadedAsync();

		general.Resume.Enabled = false;

		Assert.True(general.Resume.HasChanges);
		Assert.False(general.HasChanges);

		general.Resume.Enabled = true;
		general.Resume.MaxAgeHoursText = "36";
		Assert.True(general.Resume.HasChanges);

		general.Resume.MaxAgeHoursText = "24";
		general.Resume.MaxAttemptsText = "2";
		Assert.True(general.Resume.HasChanges);

		general.Resume.MaxAttemptsText = "1";
		Assert.False(general.Resume.HasChanges);
	}

	[Theory]
	[InlineData("0", "1", "Maximum age")]
	[InlineData("721", "1", "Maximum age")]
	[InlineData("abc", "1", "Maximum age")]
	[InlineData("", "1", "Maximum age")]
	[InlineData("-3", "1", "Maximum age")]
	[InlineData("24", "0", "Resume attempts per turn")]
	[InlineData("24", "6", "Resume attempts per turn")]
	[InlineData("24", "1.5", "Resume attempts per turn")]
	public async Task AnEntryOutOfRange_IsRefusedAtSave_NamingTheField_AndNothingIsSent(string hours, string attempts, string field)
	{
		var general = await LoadedAsync();
		general.Resume.MaxAgeHoursText = hours;
		general.Resume.MaxAttemptsText = attempts;

		Assert.True(general.Resume.HasChanges);   // an invalid entry is still an unsaved edit: the guard names the section
		Assert.False(await general.Resume.SaveAsync());

		Assert.Empty(_client.SettingsUpdates);
		Assert.Contains(field, general.ErrorText);
	}

	[Theory]
	[InlineData("1", "1")]
	[InlineData("720", "5")]
	public async Task TheLimitsThemselvesAreAccepted(string hours, string attempts)
	{
		var general = await LoadedAsync();
		general.Resume.MaxAgeHoursText = hours;
		general.Resume.MaxAttemptsText = attempts;

		Assert.True(await general.Resume.SaveAsync());

		Assert.Equal(hours, general.Resume.MaxAgeHoursText);
		Assert.Equal(attempts, general.Resume.MaxAttemptsText);
		Assert.False(general.Resume.HasChanges);
	}

	[Fact]
	public async Task Save_SendsOnlyTheChangedMembers_AndReloadsThem()
	{
		var general = await LoadedAsync();
		general.Resume.Enabled = false;
		general.Resume.MaxAgeHoursText = " 48 ";

		Assert.True(await general.Resume.SaveAsync());

		var sent = SentPatch();
		Assert.False(sent.ResumeInterruptedTurns);
		Assert.Equal(48, sent.ResumeMaxAgeHours);
		Assert.Null(sent.ResumeMaxAttempts);
		Assert.Null(sent.HttpsProxy);

		// Reloaded from the daemon's answer: the edits stay and nothing is left unsaved.
		Assert.False(general.Resume.Enabled);
		Assert.Equal("48", general.Resume.MaxAgeHoursText);
		Assert.False(general.Resume.HasChanges);
	}

	[Fact]
	public async Task TheCloseGuard_NamesTheSection()
	{
		var presenter = new FakeDialogPresenter { Answer = d => { d.CancelCommand.Execute(null); return Task.CompletedTask; } };
		var settings = SettingsTestSupport.NewSettings(_client, presenter: presenter);
		await settings.InitializeAsync();

		settings.General.Resume.Enabled = false;

		Assert.Equal(["After a restart"], settings.UnsavedTabs);
		Assert.False(await settings.ConfirmCloseAsync());
		Assert.Equal("Unsaved changes in After a restart.", Assert.Single(presenter.Shown).Message);
	}

	[Fact]
	public async Task TheWindowSave_SavesTheSectionAndAGeneralEditTogether_InOneUpdate()
	{
		var settings = SettingsTestSupport.NewSettings(_client);
		await settings.InitializeAsync();
		settings.General.HttpsProxy = "http://127.0.0.1:9";
		settings.General.Resume.MaxAttemptsText = "3";

		Assert.Equal(["General", "After a restart"], settings.UnsavedTabs);
		await settings.SaveAsync();

		var sent = SentPatch();
		Assert.Equal("http://127.0.0.1:9", sent.HttpsProxy);
		Assert.Equal(3, sent.ResumeMaxAttempts);
		Assert.False(settings.HasChanges);
	}

	// ---- TC.RCV.46 ----

	private static T Named<T>(DependencyObject root, string name) where T : FrameworkElement =>
		FindAll<T>(root).Single(e => AutomationProperties.GetName(e) == name);

	private static List<T> FindAll<T>(DependencyObject root) where T : DependencyObject
	{
		var found = new List<T>();
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			if (child is T match)
				found.Add(match);

			found.AddRange(FindAll<T>(child));
		}

		return found;
	}

	[Fact]
	public async Task TheSection_IsInGeneral_AndCarriesTheUiAutomationNames()
	{
		var general = await LoadedAsync();

		StaTestRunner.Run(() =>
		{
			var view = new GeneralSettingsView { DataContext = general };
			view.Measure(new Size(900, 1600));
			view.Arrange(new Rect(0, 0, 900, 1600));
			view.UpdateLayout();

			var enabled = Named<CheckBox>(view, Constants.Resume.EnabledAutomationName);
			var age = Named<TextBox>(view, Constants.Resume.MaxAgeAutomationName);
			var attempts = Named<TextBox>(view, Constants.Resume.AttemptsAutomationName);
			Assert.Equal(["Resume interrupted turns", "Maximum age of an interrupted turn (hours)", "Resume attempts per turn"],
				[Constants.Resume.EnabledAutomationName, Constants.Resume.MaxAgeAutomationName, Constants.Resume.AttemptsAutomationName]);
			Assert.True(enabled.IsChecked);
			Assert.Equal("24", age.Text);
			Assert.Equal("1", attempts.Text);

			// The text boxes stretch with the panel (the UI rule).
			Assert.Equal(HorizontalAlignment.Stretch, age.HorizontalAlignment);
			Assert.Equal(HorizontalAlignment.Stretch, attempts.HorizontalAlignment);

			// A typed value reaches the view model.
			age.Text = "48";
			Assert.Equal("48", general.Resume.MaxAgeHoursText);

			var texts = FindAll<TextBlock>(view);
			var restartAt = texts.FindIndex(t => t.Text == "After a restart");
			var orchestrationAt = texts.FindIndex(t => t.Text == "Orchestration");
			Assert.True(orchestrationAt >= 0 && restartAt > orchestrationAt);
		});
	}
}
