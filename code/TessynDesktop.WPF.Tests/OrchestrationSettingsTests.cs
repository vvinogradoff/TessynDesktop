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
/// FR.16.16 in Settings > General, the Orchestration section (UC.DOM.07): TC.DOM.37 (the grid view model, Reset, Save, the close guard) and TC.DOM.38 (the UI Automation names
/// on real controls and the section's place after GPT model tiers).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class OrchestrationSettingsTests
{
	private static readonly OrchestrationReachRowDto[] Defaults =
	[
		new(ReachCallerDto.Claude, [ReachTargetDto.Claude, ReachTargetDto.ApiOtherEndpoints, ReachTargetDto.Local]),
		new(ReachCallerDto.Gpt, [ReachTargetDto.Gpt, ReachTargetDto.Local]),
		new(ReachCallerDto.Api, [ReachTargetDto.ApiSameEndpoint, ReachTargetDto.Local]),
		new(ReachCallerDto.Local, [ReachTargetDto.Local]),
	];

	private readonly FakeTessynClient _client = new FakeTessynClient().AnnouncingSettings().WithSettingsValues();

	public OrchestrationSettingsTests()
	{
		Store(Defaults, defaults: true);
		var baseApplier = _client.SettingsPatchApplier!;
		_client.SettingsPatchApplier = (section, patch) =>
		{
			var applied = baseApplier(section, patch);
			if (patch is not GeneralSettingsPatch g || applied is not GeneralSettingsDto values)
				return applied;

			// What the daemon does: normalise a written table, drop it on reset.
			return g.ResetOrchestrationReach == true ? values with { OrchestrationReach = Defaults, OrchestrationReachAreDefaults = true }
				: g.OrchestrationReach != null ? values with { OrchestrationReach = Normalised(g.OrchestrationReach), OrchestrationReachAreDefaults = false }
				: values;
		};
	}

	private void Store(IReadOnlyList<OrchestrationReachRowDto> rows, bool defaults) =>
		_client.SettingsValues[RemoteProtocol.SettingsApi.GeneralSection] =
			((GeneralSettingsDto)_client.SettingsValues[RemoteProtocol.SettingsApi.GeneralSection]) with { OrchestrationReach = rows, OrchestrationReachAreDefaults = defaults };

	/// <summary>The daemon's normalisation, in short: every row, the "always" cell on, the "n/a" cells off, column order.</summary>
	private static List<OrchestrationReachRowDto> Normalised(IReadOnlyList<OrchestrationReachRowDto> rows) =>
	[
		.. Defaults.Select(d =>
		{
			var targets = rows.FirstOrDefault(r => r.Caller == d.Caller)?.Targets ?? d.Targets;
			var always = Constants.OrchestrationReach.AlwaysCell(d.Caller);
			return new OrchestrationReachRowDto(d.Caller, [.. Enum.GetValues<ReachTargetDto>()
				.Where(t => t == always || (targets.Contains(t) && !Constants.OrchestrationReach.IsNotApplicable(d.Caller, t)))]);
		}),
	];

	private async Task<GeneralSectionViewModel> LoadedAsync()
	{
		var general = new GeneralSectionViewModel(_client, NullLogger<GeneralSectionViewModel>.Instance);
		await general.InitializeAsync(RemoteProtocol.SettingsApi.Capability);
		return general;
	}

	private static ReachCellViewModel Cell(GeneralSectionViewModel general, string name) =>
		general.Orchestration.Rows.SelectMany(r => r.Cells).Single(c => c.AutomationName == name);

	private GeneralSettingsPatch SentPatch() => Assert.IsType<GeneralSettingsPatch>(Assert.Single(_client.SettingsUpdates).Patch);

	// ---- TC.DOM.37 ----

	[Fact]
	public async Task TheGrid_HasFourRowsAndFiveColumns_AlwaysCellsCheckedAndDisabled_NotApplicableCellsEmptyAndDisabled()
	{
		var general = await LoadedAsync();
		var grid = general.Orchestration;

		Assert.Equal(["Claude", "GPT", "API", "Local"], grid.Rows.Select(r => r.Label));
		Assert.Equal(["Claude", "GPT", "API same endpoint", "API other endpoints", "Local"], grid.ColumnLabels);
		Assert.All(grid.Rows, r => Assert.Equal(5, r.Cells.Count));

		var always = grid.Rows.SelectMany(r => r.Cells).Where(c => c.IsAlways).ToList();
		Assert.Equal(4, always.Count);
		Assert.All(always, c => Assert.True(c.IsChecked && !c.IsEditable));
		Assert.Equal(["Claude sessions may start Claude models", "GPT sessions may start GPT models", "API sessions may start API same endpoint models", "Local sessions may start Local models"],
			always.Select(c => c.AutomationName));

		var notApplicable = grid.Rows.SelectMany(r => r.Cells).Where(c => c.IsNotApplicable).ToList();
		Assert.Equal(["Claude", "Gpt", "Local"], notApplicable.Select(c => c.Caller.ToString()));
		Assert.All(notApplicable, c => Assert.True(!c.IsChecked && !c.IsEditable && !c.IsShown && c.Target == ReachTargetDto.ApiSameEndpoint));

		// the defaults of FR.16.8 as ticked
		Assert.Equal(Defaults.Select(d => d.Targets), grid.Current().Select(r => r.Targets));
		Assert.False(grid.HasChanges);
		Assert.False(general.HasChanges);
	}

	[Fact]
	public async Task TickingACell_SetsHasChanges_OfTheOrchestrationEditorOnly()
	{
		var general = await LoadedAsync();

		Cell(general, "Claude sessions may start GPT models").IsChecked = true;

		Assert.True(general.Orchestration.HasChanges);
		Assert.False(general.HasChanges);   // the close guard names Orchestration, not General

		Cell(general, "Claude sessions may start GPT models").IsChecked = false;
		Assert.False(general.Orchestration.HasChanges);
	}

	[Fact]
	public async Task ResetToDefaults_RestoresTheDefaults_AndIsAnEdit_SentAsResetOrchestrationReach()
	{
		Store(Normalised([new(ReachCallerDto.Gpt, [ReachTargetDto.Gpt, ReachTargetDto.Claude, ReachTargetDto.Local])]), defaults: false);
		var general = await LoadedAsync();
		Assert.True(Cell(general, "GPT sessions may start Claude models").IsChecked);
		Assert.False(general.Orchestration.HasChanges);

		general.Orchestration.ResetCommand.Execute(null);

		Assert.False(Cell(general, "GPT sessions may start Claude models").IsChecked);
		Assert.Equal(Defaults.Select(d => d.Targets), general.Orchestration.Current().Select(r => r.Targets));
		Assert.True(general.Orchestration.HasChanges);

		Assert.True(await general.Orchestration.SaveAsync());
		var sent = SentPatch();
		Assert.True(sent.ResetOrchestrationReach);
		Assert.Null(sent.OrchestrationReach);
		Assert.False(general.Orchestration.HasChanges);
	}

	[Fact]
	public async Task Save_SendsTheWholeTable_AndReloadsItNormalised()
	{
		var general = await LoadedAsync();
		Cell(general, "Claude sessions may start GPT models").IsChecked = true;
		Cell(general, "Local sessions may start API other endpoints models").IsChecked = true;

		Assert.True(await general.Orchestration.SaveAsync());

		var sent = SentPatch();
		Assert.Null(sent.ResetOrchestrationReach);
		Assert.Equal(4, sent.OrchestrationReach!.Count);
		Assert.Equal([ReachTargetDto.Claude, ReachTargetDto.Gpt, ReachTargetDto.ApiOtherEndpoints, ReachTargetDto.Local], sent.OrchestrationReach.Single(r => r.Caller == ReachCallerDto.Claude).Targets);
		Assert.Equal([ReachTargetDto.ApiOtherEndpoints, ReachTargetDto.Local], sent.OrchestrationReach.Single(r => r.Caller == ReachCallerDto.Local).Targets);

		// Reloaded from the daemon's normalised answer: the edits stay ticked and nothing is left unsaved.
		Assert.True(Cell(general, "Claude sessions may start GPT models").IsChecked);
		Assert.True(Cell(general, "Local sessions may start API other endpoints models").IsChecked);
		Assert.False(general.Orchestration.HasChanges);
	}

	[Fact]
	public async Task AnOlderDaemonThatSendsNoTable_ShowsTheDefaults_WithoutChanges()
	{
		_client.SettingsValues[RemoteProtocol.SettingsApi.GeneralSection] =
			((GeneralSettingsDto)_client.SettingsValues[RemoteProtocol.SettingsApi.GeneralSection]) with { OrchestrationReach = null };

		var general = await LoadedAsync();

		Assert.Equal(Defaults.Select(d => d.Targets), general.Orchestration.Current().Select(r => r.Targets));
		Assert.False(general.Orchestration.HasChanges);
	}

	[Fact]
	public async Task TheCloseGuard_NamesOrchestration()
	{
		var presenter = new FakeDialogPresenter { Answer = d => { d.CancelCommand.Execute(null); return Task.CompletedTask; } };
		var settings = SettingsTestSupport.NewSettings(_client, presenter: presenter);
		await settings.InitializeAsync();

		Cell(settings.General, "Claude sessions may start GPT models").IsChecked = true;

		Assert.Equal(["Orchestration"], settings.UnsavedTabs);
		Assert.False(await settings.ConfirmCloseAsync());
		Assert.Equal("Unsaved changes in Orchestration.", Assert.Single(presenter.Shown).Message);
	}

	[Fact]
	public async Task TheWindowSave_SavesTheOrchestrationEdit_AndAGeneralEditTogether_InOneUpdate()
	{
		var settings = SettingsTestSupport.NewSettings(_client);
		await settings.InitializeAsync();
		settings.General.HttpsProxy = "http://127.0.0.1:9";
		Cell(settings.General, "GPT sessions may start API other endpoints models").IsChecked = true;

		Assert.Equal(["General", "Orchestration"], settings.UnsavedTabs);
		await settings.SaveAsync();

		var sent = SentPatch();
		Assert.Equal("http://127.0.0.1:9", sent.HttpsProxy);
		Assert.NotNull(sent.OrchestrationReach);
		Assert.False(settings.HasChanges);
	}

	// ---- TC.DOM.38 ----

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
	public async Task TheSection_FollowsGptModelTiers_AndCarriesTheUiAutomationNames()
	{
		var general = await LoadedAsync();

		StaTestRunner.Run(() =>
		{
			var view = new GeneralSettingsView { DataContext = general };
			view.Measure(new Size(900, 1400));
			view.Arrange(new Rect(0, 0, 900, 1400));
			view.UpdateLayout();

			var grid = Named<StackPanel>(view, "Orchestration reach");
			Assert.NotNull(grid);

			// every cell by its name; the n/a cells exist but are hidden and disabled
			var boxes = FindAll<CheckBox>(grid);
			Assert.Equal(20, boxes.Count);
			Assert.Equal(20, boxes.Select(b => AutomationProperties.GetName(b)).Distinct().Count());
			var gptLocal = Named<CheckBox>(grid, "GPT sessions may start Local models");
			Assert.True(gptLocal.IsChecked);
			Assert.True(gptLocal.IsEnabled);
			var claudeOther = Named<CheckBox>(grid, "Claude sessions may start API other endpoints models");
			Assert.True(claudeOther.IsChecked);
			Assert.True(claudeOther.IsEnabled);
			Assert.False(Named<CheckBox>(grid, "Claude sessions may start Claude models").IsEnabled);
			var na = Named<CheckBox>(grid, "Claude sessions may start API same endpoint models");
			Assert.False(na.IsEnabled);
			Assert.NotEqual(Visibility.Visible, na.Visibility);
			Assert.True(Named<CheckBox>(grid, "API sessions may start API same endpoint models").IsChecked);

			var reset = Named<Button>(view, "Reset orchestration reach");
			Assert.Equal(Constants.OrchestrationReach.ResetLabel, reset.Content);

			// the caption line under the heading and the section after the GPT model tiers
			var texts = FindAll<TextBlock>(view);
			Assert.Contains(texts, t => t.Text == Constants.OrchestrationReach.Caption);
			var tiersAt = texts.FindIndex(t => t.Text == "GPT model tiers");
			var orchestrationAt = texts.FindIndex(t => t.Text == "Orchestration");
			Assert.True(tiersAt >= 0 && orchestrationAt > tiersAt);
		});
	}
}
