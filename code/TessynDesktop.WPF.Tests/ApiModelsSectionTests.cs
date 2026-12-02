using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.Client;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Models.Remote;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels;
using TessynDesktop.WPF.ViewModels.Settings;
using TessynDesktop.WPF.Views;
using TessynDesktop.WPF.Views.Settings;
using static System.Windows.Automation.AutomationProperties;

namespace TessynDesktop.WPF.Tests;

/// <summary>
/// The Settings tab "API Models" (FR.34.6, FR.34.7, FR.34.8): TC.AM.15 to TC.AM.22, TC.AM.27 and the Settings part of TC.AM.65, over the fake client and a scripted dialog presenter.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiModelsSectionTests
{
	private const string Create = Constants.ApiModelsSettings.CreateNewKeyLabel;

	/// <summary>A collecting logger: every formatted message, to check what the scripted presenter writes.</summary>
	private sealed class ListLogger<T> : ILogger<T>
	{
		public List<string> Lines { get; } = [];

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
	}

	private sealed class Env
	{
		public FakeTessynClient Client { get; } = new FakeTessynClient().AnnouncingSettings().WithSettingsValues();
		public FakeDialogPresenter Presenter { get; } = new();
		public Queue<string> Script { get; } = new();
		public ListLogger<ScriptedDialogPresenter> DialogLog { get; } = new();
		public List<int> ClientCallsAtDialog { get; } = [];
		public SettingsViewModel Settings { get; private set; } = null!;

		public ApiModelsSectionViewModel Section => Settings.ApiModels;

		public static async Task<Env> CreateAsync(Action<FakeTessynClient>? arrange = null, params string[] script)
		{
			var env = new Env();
			arrange?.Invoke(env.Client);
			foreach (var step in script)
				env.Script.Enqueue(step);

			var scripted = new ScriptedDialogPresenter(env.Script, env.DialogLog);
			env.Presenter.Answer = dialog =>
			{
				env.ClientCallsAtDialog.Add(env.Writes());
				return scripted.PresentAsync(dialog);
			};
			env.Settings = SettingsTestSupport.NewSettings(env.Client, presenter: env.Presenter);
			await env.Settings.InitializeAsync();
			return env;
		}

		public ApiModelRowViewModel AddRow(string name, string url = "https://openrouter.ai/api/v1", string model = "vendor/model", string? key = "or-key", int? tier = 1)
		{
			Section.AddModel();
			var row = Section.Rows[^1];
			row.DisplayName = name;
			row.EndpointUrl = url;
			row.ModelName = model;
			row.KeyOption = key;
			if (tier != null)
				row.Tier = row.Tiers[tier.Value];

			return row;
		}

		public int Calls(string prefix) => Client.Calls.Count(c => c.StartsWith(prefix, StringComparison.Ordinal));

		/// <summary>How many key writes, model saves and model deletes the client received.</summary>
		public int Writes() => Calls("apiKeys.set") + Calls("apiModels.save") + Calls("apiModels.delete");
	}

	private static ApiModelDto Stored(string id = "api:flash", string name = "Flash", string key = "or-key", int tier = 1) =>
		new(id, name, "https://openrouter.ai/api/v1", "vendor/flash", key, ApiModelTypeDto.OpenAI, false, tier, null, null, false, true, false, true);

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

	private static void Layout(FrameworkElement element)
	{
		element.Measure(new Size(900, 900));
		element.Arrange(new Rect(0, 0, 900, 900));
		element.UpdateLayout();
	}

	// â”€â”€ TC.AM.15 â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

	[Fact]
	public async Task TC_AM_15_ADaemonWithoutTheCapability_ShowsTheNote_AndHidesTheControls()
	{
		var client = new FakeTessynClient().AnnouncingSettings(RemoteProtocol.ProfilesAdmin.Capability);
		var settings = SettingsTestSupport.NewSettings(client);
		await settings.InitializeAsync();

		Assert.False(settings.ApiModels.IsAvailable);
		Assert.Contains(RemoteProtocol.ApiModelsApi.Capability, settings.ApiModels.UnavailableText);
		Assert.Equal(0, client.Calls.Count(c => c.StartsWith("api", StringComparison.Ordinal)));
		Assert.False(settings.ApiModels.HasChanges);

		StaTestRunner.Run(() =>
		{
			var view = new ApiModelsSettingsView { DataContext = settings.ApiModels };
			Layout(view);

			var shown = FindAll<TextBlock>(view).Where(t => t.IsVisible || IsShown(t)).Select(t => t.Text).ToList();
			Assert.Contains(shown, t => t.Contains("does not offer", StringComparison.Ordinal));
			Assert.DoesNotContain(FindAll<Button>(view), IsShown);
		});
	}

	private static bool IsShown(DependencyObject element)
	{
		for (var current = element; current != null; current = VisualTreeHelper.GetParent(current))
			if (current is UIElement { Visibility: not Visibility.Visible })
				return false;

		return true;
	}

	// â”€â”€ TC.AM.16 â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

	[Fact]
	public async Task TC_AM_16_TheRowsHaveTheColumnsAndTheAutomationNames_AndTheAdvancedFields()
	{
		var env = await Env.CreateAsync(c => c.ApiModels = [Stored()]);
		env.Client.StoreApiKey("or-key", "sk-test-1");
		await env.Section.ReloadAsync();
		env.Section.Rows[0].IsExpanded = true; // the Advanced content is only built once it is expanded

		StaTestRunner.Run(() =>
		{
			var view = new ApiModelsSettingsView { DataContext = env.Section };
			Layout(view);

			var names = FindAll<FrameworkElement>(view).Select(GetName).Where(n => !string.IsNullOrEmpty(n)).ToList();
			foreach (var expected in new[] { "Display name", "Endpoint URL", "Model name", "API key", "Type", "Test", "Add model", "Remove model" })
				Assert.Contains(expected, names);

			// The Advanced expander: context window, max output, vision, reasoning, echo reasoning, tier. No price field.
			foreach (var expected in new[] { "Context window", "Max output tokens", "Image input (vision)", "Reasoning", "Echo reasoning", "Orchestration tier" })
				Assert.Contains(expected, names);
			Assert.DoesNotContain(names, n => n.Contains("price", StringComparison.OrdinalIgnoreCase));
			Assert.Contains(FindAll<TextBlock>(view).Select(t => t.Text), t => t == "Unset: Claude Code assumes 200,000 tokens.");
		});
	}

	[Fact]
	public async Task TC_AM_16_TheTypeFollowsTheUrlUntilTheUserSetsIt()
	{
		var env = await Env.CreateAsync();
		var row = env.AddRow("A", url: "https://openrouter.ai/api/v1");
		Assert.Equal(ApiModelTypeDto.OpenAI, row.Type);

		row.EndpointUrl = "https://api.example.com/anthropic";
		Assert.Equal(ApiModelTypeDto.Anthropic, row.Type);
		row.EndpointUrl = "https://api.example.com/v1/messages";
		Assert.Equal(ApiModelTypeDto.Anthropic, row.Type);
		row.EndpointUrl = "https://api.example.com/v1/chat/completions";
		Assert.Equal(ApiModelTypeDto.OpenAI, row.Type);

		row.TypeChoice = ApiModelTypeDto.Anthropic; // by hand
		Assert.True(row.TypeSetByUser);
		row.EndpointUrl = "https://openrouter.ai/api/v1"; // no longer changes it
		Assert.Equal(ApiModelTypeDto.Anthropic, row.Type);
		Assert.True(row.ToDto().TypeSetByUser);
	}

	[Fact]
	public async Task TC_AM_16_EchoReasoningIsEnabledOnlyForTypeOpenAI_AndTheTierHasNoPreselectedValue()
	{
		var env = await Env.CreateAsync();
		env.Section.AddModel();
		var row = env.Section.Rows[0];

		Assert.Null(row.Tier);
		Assert.Equal(["0 Local", "1 Haiku", "2 Sonnet", "3 Opus", "4 Fable"], row.Tiers.Select(t => t.Label));
		Assert.True(row.EchoReasoningEnabled);

		row.EchoReasoning = true;
		row.TypeChoice = ApiModelTypeDto.Anthropic;
		Assert.False(row.EchoReasoningEnabled);
		Assert.False(row.ToDto().EchoReasoning); // never sent for an Anthropic type
		row.TypeChoice = ApiModelTypeDto.OpenAI;
		Assert.True(row.EchoReasoningEnabled);
		Assert.True(row.ToDto().EchoReasoning);
	}

	// â”€â”€ TC.AM.17 â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

	[Fact]
	public async Task TC_AM_17_TheKeyDropdownListsTheStoredNames_ThenCreateNew()
	{
		var env = await Env.CreateAsync(c =>
		{
			c.StoreApiKey("zeta", "sk-test-z");
			c.StoreApiKey("alpha", "sk-test-a");
		});

		Assert.Equal(["alpha", "zeta", Create], env.Section.KeyOptions);
		Assert.Equal(["alpha", "zeta"], env.Section.StoredKeys.Select(k => k.Name));

		StaTestRunner.Run(() =>
		{
			env.Section.AddModel();
			var view = new ApiModelsSettingsView { DataContext = env.Section };
			Layout(view);

			var combo = FindAll<ComboBox>(view).Single(c => GetName(c) == "API key");
			Assert.Equal(["alpha", "zeta", Create], combo.Items.Cast<string>());
		});
	}

	// â”€â”€ TC.AM.18 â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

	[Fact]
	public async Task A_new_row_starts_with_image_input_on_and_sends_it_on()
	{
		var env = await Env.CreateAsync(c => c.ApiModels = [Stored()]);

		env.Section.AddModel();

		var row = env.Section.Rows[^1];
		Assert.True(row.SupportsVision);   // FR.34.2: default on
		Assert.True(row.ToDto().SupportsVision);
	}

	[Fact]
	public async Task TC_AM_18_EditingAddingOrRemovingARow_SetsHasChanges()
	{
		var env = await Env.CreateAsync(c => c.ApiModels = [Stored()]);
		Assert.False(env.Section.HasChanges);

		env.Section.Rows[0].DisplayName = "Flash 2";
		Assert.True(env.Section.HasChanges);
		env.Section.Rows[0].DisplayName = "Flash";
		Assert.False(env.Section.HasChanges); // back to what was loaded

		env.Section.AddModel();
		Assert.True(env.Section.HasChanges); // a new, still empty (invalid) row counts
		env.Section.RemoveModel(env.Section.Rows[^1]);
		Assert.False(env.Section.HasChanges);

		env.Section.RemoveModel(env.Section.Rows[0]);
		Assert.True(env.Section.HasChanges);
	}

	[Fact]
	public async Task TC_AM_18_TheGuardNamesTheTab_DiscardStoresNothing_SaveSaves()
	{
		var env = await Env.CreateAsync(c => c.ApiModels = [Stored()], "choice:discard", "choice:save");
		env.Client.StoreApiKey("or-key", "sk-test-1");
		await env.Section.ReloadAsync();
		env.Section.Rows[0].DisplayName = "Flash renamed";

		Assert.Equal(["API Models"], env.Settings.UnsavedTabs);

		Assert.True(await env.Settings.ConfirmCloseAsync()); // Discard
		Assert.Contains("Unsaved changes in API Models.", env.Presenter.Shown.Last().Message);
		Assert.Empty(env.Client.ApiModelSaves);
		Assert.Empty(env.Client.ApiKeySets);

		Assert.True(await env.Settings.ConfirmCloseAsync()); // Save, then close
		Assert.Equal("Flash renamed", Assert.Single(env.Client.ApiModelSaves).DisplayName);
		Assert.False(env.Settings.HasChanges);
	}

	// â”€â”€ TC.AM.19 â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

	[Fact]
	public async Task TC_AM_19_TwoCreateNewRows_BothDialogsComeBeforeAnyCall_ThenEverythingIsWritten()
	{
		var env = await Env.CreateAsync(null, "key:first-key=sk-test-1", "key:second-key=sk-test-2");
		env.AddRow("One", key: Create);
		env.AddRow("Two", key: Create);

		Assert.True(await env.Section.SaveAsync());

		Assert.Equal([0, 0], env.ClientCallsAtDialog); // both dialogs answered before anything was written
		Assert.Equal([KeyDialogOrder("One"), KeyDialogOrder("Two")], env.Presenter.Shown.Select(d => d.Message));
		Assert.Equal([("first-key", "sk-test-1"), ("second-key", "sk-test-2")], env.Client.ApiKeySets);
		Assert.Equal(["first-key", "second-key"], env.Client.ApiModelSaves.Select(m => m.ApiKeyName));
		Assert.Equal(["api:one", "api:two"], env.Section.Rows.Select(r => r.Id));
		Assert.False(env.Section.HasChanges);
	}

	private static string KeyDialogOrder(string model) => string.Format(Constants.ApiModelsSettings.KeyDialogPromptFormat, model);

	[Fact]
	public async Task TC_AM_19_CancellingTheSecondDialog_WritesNothing_AndKeepsTheEdits()
	{
		var env = await Env.CreateAsync(null, "key:first-key=sk-test-1", "cancel");
		var one = env.AddRow("One", key: Create);
		var two = env.AddRow("Two", key: Create);

		Assert.False(await env.Section.SaveAsync());

		Assert.Empty(env.Client.ApiKeySets);
		Assert.Empty(env.Client.ApiModelSaves);
		Assert.Equal(0, env.Writes());
		Assert.Equal([one, two], env.Section.Rows);
		Assert.True(env.Section.HasChanges);
		Assert.True(one.IsCreateNewKey && two.IsCreateNewKey);
		Assert.Equal(Constants.ApiModelsSettings.SaveCancelledMessage, env.Section.StatusText);
	}

	// â”€â”€ TC.AM.20 â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

	[Fact]
	public async Task TC_AM_20_ValidationErrorsStopTheSaveBeforeAnyDialog()
	{
		var env = await Env.CreateAsync(null, "key:k=sk-test-1");
		env.AddRow("One", key: Create);
		env.AddRow("Bad", url: "ftp://nope.example.com", key: Create);

		Assert.False(await env.Section.SaveAsync());

		Assert.Empty(env.Presenter.Shown);
		Assert.Equal(0, env.Writes());
		Assert.Equal(ApiModelRuleConstants.UrlSchemeMessage, env.Section.Rows[1].ErrorFor("endpointUrl"));
		Assert.Equal(Constants.ApiModelsSettings.FixRowsMessage, env.Section.ErrorText);
	}

	[Fact]
	public async Task TC_AM_20_TheWritesGoKeysThenSavesThenDeletes()
	{
		var env = await Env.CreateAsync(c => c.ApiModels = [Stored("api:old", "Old")], "key:new-key=sk-test-9");
		env.Client.StoreApiKey("or-key", "sk-test-1");
		await env.Section.ReloadAsync();
		env.Client.Calls.Clear();
		env.Section.RemoveModel(env.Section.Rows[0]);
		env.AddRow("Fresh", key: Create);

		Assert.True(await env.Section.SaveAsync());

		var writes = env.Client.Calls.Where(c => c.StartsWith("apiKeys.set") || c.StartsWith("apiModels.save") || c.StartsWith("apiModels.delete")).ToList();
		Assert.Equal(["apiKeys.set:new-key", "apiModels.save:new", "apiModels.delete:api:old"], writes);
	}

	[Fact]
	public async Task TC_AM_20_AKeyNameGivenInAnEarlierDialogOfTheSameSave_IsRefusedInTheLaterOne()
	{
		var env = await Env.CreateAsync();
		var refusals = new List<string?>();
		var answers = new Queue<(string Name, string Value)>([("same", "sk-test-1"), ("same", "sk-test-2"), ("other", "sk-test-2")]);
		env.Presenter.Answer = dialog =>
		{
			// A user who is refused stays in the dialog and types again.
			while (!dialog.Outcome.IsCompleted && answers.Count > 0)
			{
				var (name, value) = answers.Dequeue();
				dialog.InputText = name;
				dialog.SecretText = value;
				dialog.AcceptCommand.Execute(null);
				if (!dialog.Outcome.IsCompleted)
					refusals.Add(dialog.Error);
			}

			return Task.CompletedTask;
		};
		env.AddRow("One", key: Create);
		env.AddRow("Two", key: Create);

		Assert.True(await env.Section.SaveAsync());

		Assert.Equal([("same", "sk-test-1"), ("other", "sk-test-2")], env.Client.ApiKeySets);
		Assert.Equal(["'same' was already given in an earlier dialog of this Save."], refusals);
	}

	[Fact]
	public async Task TC_AM_20_ADuplicateNameAmongStoredKeys_IsRefusedInTheDialog()
	{
		var env = await Env.CreateAsync(c => c.StoreApiKey("taken", "sk-test-0"), "key:taken=sk-test-1");
		env.AddRow("One", key: Create);

		Assert.False(await env.Section.SaveAsync()); // the scripted answer was refused, so the dialog ended cancelled

		Assert.Equal("A key named 'taken' already exists.", env.Presenter.Shown.Single().Error);
		Assert.Empty(env.Client.ApiKeySets);
		Assert.Empty(env.Client.ApiModelSaves);
	}

	[Fact]
	public async Task TC_AM_20_TheKeyValueIsGoneFromTheDialogViewModelAfterTheAnswer_AndNeverPrinted()
	{
		var env = await Env.CreateAsync(null, "key:or-test=sk-test-secret-1");
		env.AddRow("One", key: Create);

		Assert.True(await env.Section.SaveAsync());

		var dialog = Assert.Single(env.Presenter.Shown);
		Assert.Equal(string.Empty, dialog.SecretText);
		Assert.DoesNotContain("sk-test-secret-1", (await dialog.Outcome).ToString());
		Assert.DoesNotContain("sk-test-secret-1", new KeyDialogResult("or-test", "sk-test-secret-1").ToString());
		Assert.Equal([("or-test", "sk-test-secret-1")], env.Client.ApiKeySets);
	}

	[Fact]
	public async Task TC_AM_20_AFailingModelSave_ShowsItsErrorOnItsRow_KeepsTheEdits_AndReloads()
	{
		var env = await Env.CreateAsync(null, "key:k1=sk-test-1");
		env.Client.ApiModelSaveFailure = m => m.DisplayName == "Bad" ? new TessynRpcException(RemoteProtocol.ErrorCodes.InvalidParams, "'displayName': Another API model already has this display name.") : null;
		env.AddRow("Good", key: Create);
		var bad = env.AddRow("Bad", key: "k1-not-created");

		Assert.False(await env.Section.SaveAsync());

		Assert.Contains("Another API model already has this display name.", bad.ErrorText);
		Assert.Contains(bad, env.Section.Rows);
		Assert.Equal("Bad", bad.DisplayName);
		Assert.True(bad.IsDirty);
		Assert.Equal(["api:good"], env.Client.ApiModels.Select(m => m.Id)); // the good one was written
		Assert.Contains(env.Section.Rows, r => r.Id == "api:good");
		Assert.True(env.Calls("apiModels.list") >= 2); // reloaded
	}

	// â”€â”€ TC.AM.21 â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

	[Fact]
	public async Task TC_AM_21_TheKeyEntry_SetsNameAndValue_Accepts_AndLogsTheKeyNeverTheValue()
	{
		var log = new ListLogger<ScriptedDialogPresenter>();
		var service = new DialogService(new ScriptedDialogPresenter(["key:or-test=sk-test-1"], log), new ImmediateUiDispatcher());

		var answer = await service.KeyAsync(new KeyDialogRequest(Constants.ApiModelsSettings.KeyDialogTitle, "p", "x"));

		Assert.Equal("or-test", answer!.Name);
		Assert.Equal("sk-test-1", answer.Value);
		var line = Assert.Single(log.Lines);
		Assert.Contains("dialog 'New API key' (Key) answered with key:or-test", line);
		Assert.DoesNotContain("sk-test-1", line);
	}

	[Fact]
	public async Task TC_AM_21_Cancel_Cancels_AndAKeyEntryOnAnotherDialogKind_CancelsItWithoutLoggingTheValue()
	{
		var log = new ListLogger<ScriptedDialogPresenter>();
		var service = new DialogService(new ScriptedDialogPresenter(["cancel", "key:a=sk-test-2", "key:b=sk-test-3", "key:c=sk-test-4"], log), new ImmediateUiDispatcher());

		Assert.Null(await service.KeyAsync(new KeyDialogRequest("t", "p", "x")));
		Assert.Null(await service.InputAsync(new InputDialogRequest("t", "p")));
		Assert.Null(await service.ChoiceAsync(new ChoiceDialogRequest("t", "m", [new DialogChoice("id", "label")])));
		Assert.False(await service.ConfirmAsync(new ConfirmDialogRequest("t", "m", "Yes")));

		Assert.Equal(4, log.Lines.Count);
		Assert.DoesNotContain(log.Lines, l => l.Contains("sk-test", StringComparison.Ordinal));
	}

	[Fact]
	public async Task TC_AM_21_ReplaceValue_TakesOnlyTheValue_WhenTheNameIsFixed()
	{
		var service = new DialogService(new ScriptedDialogPresenter(["key:ignored=sk-test-7"], new ListLogger<ScriptedDialogPresenter>()), new ImmediateUiDispatcher());

		var answer = await service.KeyAsync(new KeyDialogRequest("t", "p", "fixed-name", NameReadOnly: true));

		Assert.Equal(("fixed-name", "sk-test-7"), (answer!.Name, answer.Value));
	}

	// â”€â”€ TC.AM.22 â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

	[Fact]
	public async Task TC_AM_22_ReplaceValue_OpensTheDialogWithTheNameFixed_AndStoresAtOnce()
	{
		var env = await Env.CreateAsync(c => c.StoreApiKey("or-key", "sk-test-old"), "key:or-key=sk-test-new");

		await env.Section.ReplaceKeyAsync(env.Section.StoredKeys.Single());

		var dialog = Assert.Single(env.Presenter.Shown);
		Assert.True(dialog.NameReadOnly);
		Assert.Equal("or-key", dialog.InputText);
		Assert.Equal([("or-key", "sk-test-new")], env.Client.ApiKeySets);
		Assert.Contains("or-key", env.Section.StatusText);
	}

	[Fact]
	public async Task TC_AM_22_DeleteOfAKeyInUse_ShowsTheRefusal_AndDeletesNothing()
	{
		var env = await Env.CreateAsync(c => c.ApiModels = [Stored()]);
		env.Client.StoreApiKey("or-key", "sk-test-1");
		await env.Section.ReloadAsync();

		await env.Section.DeleteKeyAsync(env.Section.StoredKeys.Single());

		Assert.Equal("Key 'or-key' is used by: Flash.", env.Section.ErrorText);
		Assert.Equal(["or-key"], env.Client.ApiKeyNames);
		Assert.Equal(["or-key", Create], env.Section.KeyOptions);
	}

	[Fact]
	public async Task TC_AM_22_DeleteOfAnUnusedKey_Succeeds_AndRemovesItFromTheDropdowns()
	{
		var env = await Env.CreateAsync(c =>
		{
			c.StoreApiKey("unused", "sk-test-1");
			c.StoreApiKey("other", "sk-test-2");
		});

		await env.Section.DeleteKeyAsync(env.Section.StoredKeys.Single(k => k.Name == "unused"));

		Assert.Equal(["other"], env.Client.ApiKeyNames);
		Assert.Equal(["other", Create], env.Section.KeyOptions);
		Assert.Equal(["other"], env.Section.StoredKeys.Select(k => k.Name));
		Assert.Null(env.Section.ErrorText);
	}

	// â”€â”€ TC.AM.27 â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

	[Fact]
	public async Task TC_AM_27_TheTestButtonOfOneRowIsBusy_WhileTheOtherRowsStayUsable()
	{
		var env = await Env.CreateAsync();
		var release = new TaskCompletionSource<ApiModelTestResultDto>();
		env.Client.ApiModelTestBehavior = _ => release.Task;
		var first = env.AddRow("First");
		var second = env.AddRow("Second");

		var running = env.Section.TestAsync(first);

		Assert.True(first.IsTesting);
		Assert.False(first.CanTest);
		Assert.True(second.CanTest);
		Assert.False(second.IsTesting);

		release.SetResult(new ApiModelTestResultDto(ApiModelTestOutcomeDto.AnswersButNoToolCall, "It answered with text.", 2400));
		await running;

		Assert.False(first.IsTesting);
		Assert.True(first.CanTest);
		Assert.Equal("Answers but no tool call (2.4 s). It answered with text.", first.TestResultText);
		Assert.Equal("First", Assert.Single(env.Client.ApiModelTests).DisplayName); // the row as it is on screen, even unsaved
	}

	[Theory]
	[InlineData(ApiModelTestOutcomeDto.CallsTools, "Calls tools")]
	[InlineData(ApiModelTestOutcomeDto.KeyRejected, "Key rejected")]
	[InlineData(ApiModelTestOutcomeDto.ModelUnknown, "Model unknown")]
	[InlineData(ApiModelTestOutcomeDto.Reachable, "Reachable")]
	[InlineData(ApiModelTestOutcomeDto.Unreachable, "Unreachable")]
	public async Task TC_AM_27_TheOutcomeIsShownAsTextWithTheTime(ApiModelTestOutcomeDto outcome, string label)
	{
		var env = await Env.CreateAsync();
		env.Client.ApiModelTestAnswer = new ApiModelTestResultDto(outcome, "detail text", 850);
		var row = env.AddRow("One");

		await env.Section.TestAsync(row);

		Assert.Equal($"{label} (850 ms). detail text", row.TestResultText);
	}

	[Fact]
	public async Task TC_AM_27_ARowOnCreateNew_CannotBeTested_AndTheTooltipSaysWhy()
	{
		var env = await Env.CreateAsync();
		var row = env.AddRow("One", key: Create);

		Assert.False(row.CanTest);
		Assert.Equal("Save the new key first.", row.TestTooltip);

		await env.Section.TestAsync(row);
		Assert.Empty(env.Client.ApiModelTests);

		row.KeyOption = null;
		row.KeyOption = "or-key";
		Assert.True(row.CanTest);
		Assert.NotEqual("Save the new key first.", row.TestTooltip);
	}

	[Fact]
	public async Task TC_AM_27_ATestFailure_IsShownOnTheRow_AndTheButtonIsFreeAgain()
	{
		var env = await Env.CreateAsync();
		env.Client.ApiException = new TessynRpcException(-32000, "Test is not available");
		var row = env.AddRow("One");

		await env.Section.TestAsync(row);

		Assert.Equal("Test failed: Test is not available", row.TestResultText);
		Assert.False(row.IsTesting);
	}

	// â”€â”€ TC.AM.65 (Settings part) â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

	[Fact]
	public async Task TC_AM_65_ARowWithoutATier_ShowsTheMessage_AndTheSaveWritesNothing()
	{
		var env = await Env.CreateAsync();
		env.AddRow("One", tier: null);

		Assert.False(await env.Section.SaveAsync());

		Assert.Equal(ApiModelRuleConstants.TierRequiredMessage, env.Section.Rows[0].ErrorFor("tier"));
		Assert.Contains(ApiModelRuleConstants.TierRequiredMessage, env.Section.Rows[0].ErrorText);
		Assert.True(env.Section.Rows[0].IsExpanded); // the Advanced expander opens so the message is not hidden
		Assert.Equal(0, env.Writes());
	}

	[Fact]
	public void TC_AM_65_TheTierDropdown_OffersOnlyZeroToFour()
	{
		Assert.Equal([0, 1, 2, 3, 4], Constants.ApiModelsSettings.Tiers.Select(t => t.Value));
	}

	[Theory]
	[InlineData("999", true)]
	[InlineData("1000", false)]
	[InlineData("10,000,000", false)]
	[InlineData("10000001", true)]
	[InlineData("abc", true)]
	public async Task TheContextWindowIsChecked(string text, bool invalid)
	{
		var env = await Env.CreateAsync();
		var row = env.AddRow("One");
		row.ContextWindowText = text;

		Assert.False(await env.Section.SaveAsync() && invalid);
		Assert.Equal(invalid, row.ErrorFor("contextWindow") != null);
	}

	[Fact]
	public async Task TwoRowsWithTheSameDisplayName_AreRefused_CaseInsensitively()
	{
		var env = await Env.CreateAsync();
		env.AddRow("Same");
		var other = env.AddRow("same");

		Assert.False(await env.Section.SaveAsync());

		Assert.Equal(ApiModelRuleConstants.DisplayNameDuplicateMessage, other.ErrorFor("displayName"));
	}

	[Fact]
	public async Task AChangedNotification_ReloadsAnUntouchedTab_ButNeverOverwritesAnEdit()
	{
		var env = await Env.CreateAsync();
		env.Client.ApiModels = [Stored()];

		await env.Section.OnChangedAsync();
		Assert.Equal(["api:flash"], env.Section.Rows.Select(r => r.Id));

		env.Section.Rows[0].DisplayName = "Edited";
		env.Client.ApiModels = [Stored(), Stored("api:pro", "Pro")];
		await env.Section.OnChangedAsync();

		Assert.Single(env.Section.Rows);
		Assert.Equal("Edited", env.Section.Rows[0].DisplayName);
	}
}

