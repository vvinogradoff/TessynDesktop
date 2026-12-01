using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TessynDesktop.Client;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Models.Remote;
using TessynDesktop.WPF.Services;

namespace TessynDesktop.WPF.ViewModels.Settings;

/// <summary>
/// The API Models tab (FR.34.6, FR.34.7, FR.34.8): inline editable rows for the hosted models, a Test button per row, and the list of stored keys. It is an editor of the window's
/// Save (<see cref="ISettingsEditor"/>): the rows wait for Save, count in <see cref="HasChanges"/> and in the unsaved-changes guard. The stored-keys list acts at once.
/// The Save flow is FR.34.7: validate every row, collect every key dialog (any Cancel aborts everything), then write keys, models and deletes. A key value lives only in a
/// dialog's answer and is dropped as soon as it is sent. Contains no WPF types.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class ApiModelsSectionViewModel : SettingsSectionViewModel, ISettingsEditor
{
	private static readonly IReadOnlyList<ApiTierOption> TierOptions =
		[.. Constants.ApiModelsSettings.Tiers.Select(t => new ApiTierOption(t.Value, t.Label))];

	private readonly ITessynClient _client;
	private readonly IDialogService _dialogs;
	private readonly ILogger<ApiModelsSectionViewModel> _logger;
	private readonly List<ApiModelRowViewModel> _removed = [];
	private bool _saving;
	private int _reloadGeneration;

	public ApiModelsSectionViewModel(ITessynClient client, IDialogService dialogs, ILogger<ApiModelsSectionViewModel> logger)
	{
		_client = client;
		_dialogs = dialogs;
		_logger = logger;
		KeyOptions.Add(Constants.ApiModelsSettings.CreateNewKeyLabel);
		Rows.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasChanges));
	}

	public override string Title => Constants.ApiModelsSettings.Title;

	public string Help => Constants.ApiModelsSettings.Help;

	public string ContextWindowHint => Constants.ApiModelsSettings.ContextWindowHint;

	public ObservableCollection<ApiModelRowViewModel> Rows { get; } = [];

	/// <summary>The stored keys with Replace valueâ€¦ and Delete (they act at once).</summary>
	public ObservableCollection<ApiKeyRowViewModel> StoredKeys { get; } = [];

	/// <summary>The dropdown entries every row shares: the stored key names (and the names loaded rows point at), then Create newâ€¦.</summary>
	public ObservableCollection<string> KeyOptions { get; } = [];

	public bool HasChanges => IsAvailable && (_removed.Count > 0 || Rows.Any(r => r.IsDirty));

	public async Task InitializeAsync()
	{
		if (_client.ServerInfo?.Capabilities.Contains(RemoteProtocol.ApiModelsApi.Capability) != true)
		{
			MakeUnavailable(RemoteProtocol.ApiModelsApi.Capability);
			return;
		}

		await ReloadAsync();
	}

	/// <summary>Drops the edits and reads the keys and the models again.</summary>
	public async Task ReloadAsync()
	{
		if (!IsAvailable)
			return;

		var generation = Interlocked.Increment(ref _reloadGeneration);
		try
		{
			var keys = await _client.ApiKeysListAsync();
			var models = await _client.ApiModelsListAsync();
			if (generation != Volatile.Read(ref _reloadGeneration))
				return;

			Fill(keys.Keys, models.Models, keep: []);
			ErrorText = null;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Reading the API models failed");
			ErrorText = ex.Message;
		}
	}

	/// <summary>An <c>apiModels.changed</c> arrived. The keys are always re-read; the models only while nothing is being edited or saved (an edit is never overwritten).</summary>
	public async Task OnChangedAsync()
	{
		if (!IsAvailable || _saving)
			return;

		if (!HasChanges)
		{
			await ReloadAsync();
			return;
		}

		try
		{
			var keys = await _client.ApiKeysListAsync();
			RefreshKeys(keys.Keys);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Reading the API keys failed");
		}
	}

	[RelayCommand]
	public void AddModel()
	{
		var row = NewRow();
		row.IsExpanded = true; // the tier is required and has no default: a new row shows the Advanced fields
		Rows.Add(row);
		Watch(row);
		OnPropertyChanged(nameof(HasChanges));
	}

	[RelayCommand]
	public void RemoveModel(ApiModelRowViewModel? row)
	{
		if (row == null || !Rows.Remove(row))
			return;

		row.Edited -= OnRowEdited;
		if (!row.IsNew)
			_removed.Add(row);

		OnPropertyChanged(nameof(HasChanges));
	}

	/// <summary>Runs the Test of FR.34.8 on the row as it is on screen. Only this row is busy; the others stay usable.</summary>
	[RelayCommand]
	public async Task TestAsync(ApiModelRowViewModel? row)
	{
		if (row is not { CanTest: true })
			return;

		if (!row.Validate(OtherNames(row)))
			return;

		row.IsTesting = true;
		row.TestResultText = null;
		try
		{
			var result = await _client.ApiModelsTestAsync(row.ToDto());
			row.TestResultText = string.Format(
				Constants.ApiModelsSettings.TestOutcomeFormat, OutcomeLabel(result.Outcome), FormatElapsed(result.ElapsedMs), result.Detail).TrimEnd();
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Testing an API model failed");
			row.TestResultText = string.Format(Constants.ApiModelsSettings.TestFailedFormat, ex.Message);
		}
		finally
		{
			row.IsTesting = false;
		}
	}

	/// <summary>Replace valueâ€¦: asks for a new value of a stored key (the name is fixed) and stores it at once.</summary>
	[RelayCommand]
	public async Task ReplaceKeyAsync(ApiKeyRowViewModel? key)
	{
		if (key == null)
			return;

		ClearMessages();
		var answer = await _dialogs.KeyAsync(new KeyDialogRequest(
			Constants.ApiModelsSettings.ReplaceDialogTitle, string.Format(Constants.ApiModelsSettings.ReplaceDialogPromptFormat, key.Name), key.Name, NameReadOnly: true));
		if (answer == null)
			return;

		try
		{
			await _client.ApiKeysSetAsync(key.Name, answer.Value);
			answer = null; // the value is gone from this scope as soon as it is sent
			StatusText = string.Format(Constants.ApiModelsSettings.KeyStoredFormat, key.Name);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Replacing an API key failed");
			ErrorText = ex.Message;
		}

		await RefreshKeysFromDaemonAsync();
	}

	/// <summary>Delete: removes a stored key at once. The daemon refuses while a model uses it and names the models.</summary>
	[RelayCommand]
	public async Task DeleteKeyAsync(ApiKeyRowViewModel? key)
	{
		if (key == null)
			return;

		ClearMessages();
		try
		{
			await _client.ApiKeysDeleteAsync(key.Name);
			StatusText = string.Format(Constants.ApiModelsSettings.KeyDeletedFormat, key.Name);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Deleting an API key failed");
			ErrorText = ex.Message;
		}

		await RefreshKeysFromDaemonAsync();
	}

	/// <summary>
	/// FR.34.7: validate every row, ask every key dialog, then write. True when nothing was left unsaved; false when a row is invalid, a dialog was cancelled (nothing is
	/// written, the edits stay) or a write failed (its error is on its row).
	/// </summary>
	public async Task<bool> SaveAsync()
	{
		if (!IsAvailable || _saving)
			return false;

		_saving = true;
		try
		{
			ClearMessages();

			// 1. Validate every row; any error stops the Save before anything is written.
			var valid = true;
			foreach (var row in Rows)
				valid &= row.Validate(OtherNames(row));
			if (!valid)
			{
				ErrorText = Constants.ApiModelsSettings.FixRowsMessage;
				return false;
			}

			// 2. Collect the key dialogs, in row order. Cancelling any of them aborts the whole Save.
			var newKeys = new List<(ApiModelRowViewModel Row, string Name, string Value)>();
			var given = new List<string>();
			foreach (var row in Rows.Where(r => r.IsCreateNewKey).ToList())
			{
				var answer = await _dialogs.KeyAsync(new KeyDialogRequest(
					Constants.ApiModelsSettings.KeyDialogTitle,
					string.Format(Constants.ApiModelsSettings.KeyDialogPromptFormat, row.DisplayName.Trim()),
					ApiEndpointResolver.SuggestKeyName(row.EndpointUrl),
					ValidateName: name => CheckNewKeyName(name, given)));
				if (answer == null)
				{
					newKeys.Clear();
					StatusText = Constants.ApiModelsSettings.SaveCancelledMessage;
					return false;
				}

				given.Add(answer.Name);
				newKeys.Add((row, answer.Name, answer.Value));
			}

			// 3. Write: every new key, then every changed or new model, then every removed model.
			var failed = new List<ApiModelRowViewModel>();
			var keyFailed = new HashSet<ApiModelRowViewModel>();
			for (var i = 0; i < newKeys.Count; i++)
			{
				var (row, name, value) = newKeys[i];
				try
				{
					await _client.ApiKeysSetAsync(name, value);

					// The key is stored: the row points at it from now on, so a later failure of its model save does not ask for the value again.
					EnsureOption(name);
					row.KeyOption = name;
				}
				catch (Exception ex)
				{
					_logger.LogWarning(ex, "Storing an API key failed");
					row.ShowError(ex.Message);
					keyFailed.Add(row);
					failed.Add(row);
				}
				finally
				{
					newKeys[i] = (row, name, string.Empty); // the value is dropped as soon as it is sent
				}
			}

			foreach (var row in Rows.ToList())
			{
				if (keyFailed.Contains(row) || !row.IsDirty)
					continue;

				try
				{
					await _client.ApiModelsSaveAsync(row.ToDto());
				}
				catch (Exception ex)
				{
					_logger.LogWarning(ex, "Saving an API model failed");
					row.ShowError(ex.Message);
					failed.Add(row);
				}
			}

			foreach (var row in _removed.ToList())
			{
				try
				{
					await _client.ApiModelsDeleteAsync(row.Id);
					_removed.Remove(row);
				}
				catch (Exception ex)
				{
					_logger.LogWarning(ex, "Deleting an API model failed");
					ErrorText = ex.Message;
				}
			}

			// 4. Reload the daemon's state; a row whose write failed keeps its edits and its error.
			var deleteFailed = _removed.Count > 0;
			_removed.Clear();
			await ReloadKeepingAsync(failed);
			if (failed.Count > 0 || deleteFailed)
			{
				ErrorText ??= Constants.ApiModelsSettings.SomeNotSavedMessage;
				return false;
			}

			StatusText = Constants.Settings.Saved;
			return true;
		}
		finally
		{
			_saving = false;
			OnPropertyChanged(nameof(HasChanges));
		}
	}

	/// <summary>The keys and models are read again; the rows in <paramref name="keep"/> stay as they are (their edits and messages), the others take the daemon's state.</summary>
	private async Task ReloadKeepingAsync(IReadOnlyList<ApiModelRowViewModel> keep)
	{
		try
		{
			var keys = await _client.ApiKeysListAsync();
			var models = await _client.ApiModelsListAsync();
			Fill(keys.Keys, models.Models, keep);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Reading the API models after a save failed");
			ErrorText = ex.Message;
		}
	}

	private async Task RefreshKeysFromDaemonAsync()
	{
		try
		{
			var keys = await _client.ApiKeysListAsync();
			RefreshKeys(keys.Keys);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Reading the API keys failed");
			ErrorText ??= ex.Message;
		}
	}

	private void Fill(IReadOnlyList<ApiKeyInfoDto> keys, IReadOnlyList<ApiModelDto> models, IReadOnlyList<ApiModelRowViewModel> keep)
	{
		foreach (var row in Rows)
			row.Edited -= OnRowEdited;

		var rows = new List<ApiModelRowViewModel>();
		var keptById = keep.Where(r => !r.IsNew).ToDictionary(r => r.Id);
		foreach (var model in models)
		{
			if (keptById.TryGetValue(model.Id, out var kept))
				rows.Add(kept); // a row whose update failed keeps its edits (its baseline stays the one it was loaded with)
			else
				rows.Add(ApiModelRowViewModel.From(model, TierOptions, KeyOptions));
		}

		rows.AddRange(keep.Where(r => r.IsNew));

		_removed.Clear();
		SetKeys(keys, models, rows);
		Rows.Clear();
		foreach (var row in rows)
		{
			Rows.Add(row);
			Watch(row);
		}

		OnPropertyChanged(nameof(HasChanges));
	}

	private void RefreshKeys(IReadOnlyList<ApiKeyInfoDto> keys)
	{
		SetKeys(keys, [], [.. Rows], useRowModels: true);
	}

	/// <summary>Rebuilds the stored-keys list and the dropdown entries.</summary>
	private void SetKeys(IReadOnlyList<ApiKeyInfoDto> keys, IReadOnlyList<ApiModelDto> models, IReadOnlyList<ApiModelRowViewModel> rows, bool useRowModels = false)
	{
		var names = useRowModels
			? rows.Where(r => !r.IsNew).ToDictionary(r => r.Id, r => r.DisplayName)
			: models.ToDictionary(m => m.Id, m => m.DisplayName);

		StoredKeys.Clear();
		foreach (var key in keys)
			StoredKeys.Add(new ApiKeyRowViewModel(key.Name, [.. key.UsedBy.Select(id => names.GetValueOrDefault(id, id))]));

		var options = keys.Select(k => k.Name).ToList();

		// A name a row points at that is not stored stays in the dropdown, so the row still shows it (its hint says the key is missing).
		foreach (var row in rows)
			if (row.KeyOption is { } chosen && chosen != Constants.ApiModelsSettings.CreateNewKeyLabel && !options.Contains(chosen, StringComparer.OrdinalIgnoreCase))
				options.Add(chosen);
		foreach (var model in models)
			if (model.ApiKeyName.Length > 0 && !options.Contains(model.ApiKeyName, StringComparer.OrdinalIgnoreCase))
				options.Add(model.ApiKeyName);

		options.Add(Constants.ApiModelsSettings.CreateNewKeyLabel);

		// The shared list changes in place (never cleared): a dropdown whose selected entry leaves the list forgets its selection.
		for (var i = KeyOptions.Count - 1; i >= 0; i--)
			if (!options.Contains(KeyOptions[i]))
				KeyOptions.RemoveAt(i);

		for (var i = 0; i < options.Count; i++)
		{
			if (i < KeyOptions.Count && KeyOptions[i] == options[i])
				continue;

			var existing = KeyOptions.IndexOf(options[i]);
			if (existing >= 0)
				KeyOptions.Move(existing, i);
			else
				KeyOptions.Insert(i, options[i]);
		}
	}

	/// <summary>Adds a stored name to the dropdown, before Create newâ€¦, when it is not there yet.</summary>
	private void EnsureOption(string name)
	{
		if (!KeyOptions.Contains(name))
			KeyOptions.Insert(Math.Max(0, KeyOptions.Count - 1), name);
	}

	private ApiModelRowViewModel NewRow() => new(TierOptions, KeyOptions);

	private void Watch(ApiModelRowViewModel row) => row.Edited += OnRowEdited;

	private void OnRowEdited(object? sender, EventArgs e) => OnPropertyChanged(nameof(HasChanges));

	private IEnumerable<string> OtherNames(ApiModelRowViewModel row) => Rows.Where(r => !ReferenceEquals(r, row)).Select(r => r.DisplayName);

	/// <summary>The checks of the key dialog's name (FR.34.7): the rules, unique among the stored keys and among the names given earlier in this Save.</summary>
	private string? CheckNewKeyName(string name, IReadOnlyList<string> given)
	{
		if (!ApiKeyRules.IsValidName(name))
			return ApiModelRuleConstants.KeyNameInvalidMessage;
		if (given.Any(g => string.Equals(g, name, StringComparison.OrdinalIgnoreCase)))
			return string.Format(Constants.ApiModelsSettings.KeyNameGivenAboveFormat, name);
		if (StoredKeys.Any(k => string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase)))
			return string.Format(Constants.ApiModelsSettings.KeyNameTakenFormat, name);

		return null;
	}

	private static string OutcomeLabel(ApiModelTestOutcomeDto outcome) => outcome switch
	{
		ApiModelTestOutcomeDto.CallsTools => "Calls tools",
		ApiModelTestOutcomeDto.AnswersButNoToolCall => "Answers but no tool call",
		ApiModelTestOutcomeDto.KeyRejected => "Key rejected",
		ApiModelTestOutcomeDto.ModelUnknown => "Model unknown",
		ApiModelTestOutcomeDto.Reachable => "Reachable",
		ApiModelTestOutcomeDto.Unreachable => "Unreachable",
		_ => outcome.ToString(),
	};

	private static string FormatElapsed(long milliseconds) =>
		milliseconds < 1000 ? $"{milliseconds} ms" : $"{milliseconds / 1000.0:0.0} s";
}

