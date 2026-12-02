using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using TessynDesktop.Client;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.ViewModels.Settings;

/// <summary>One entry of the orchestration tier dropdown (FR.34.6): <c>0 Local</c> to <c>4 Fable</c>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ApiTierOption(int Value, string Label)
{
	public override string ToString() => Label;
}

/// <summary>
/// One editable row of the API Models tab (FR.34.6). Holds what the user typed and the daemon's baseline it is measured against. It never holds a key value: the key is only a
/// name, or <see cref="Constants.ApiModelsSettings.CreateNewKeyLabel"/> until the Save flow asks for a value (FR.34.7). Contains no WPF types.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class ApiModelRowViewModel : ObservableObject
{
	private readonly Dictionary<string, string> _fieldErrors = [];
	private string _baseline = string.Empty;

	[ObservableProperty]
	private string _displayName = string.Empty;

	[ObservableProperty]
	private string _endpointUrl = string.Empty;

	[ObservableProperty]
	private string _modelName = string.Empty;

	/// <summary>The selected entry of the API key dropdown: a stored key name, <see cref="Constants.ApiModelsSettings.CreateNewKeyLabel"/>, or null.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsCreateNewKey), nameof(CanTest), nameof(TestTooltip))]
	private string? _keyOption;

	[ObservableProperty]
	private ApiTierOption? _tier;

	[ObservableProperty]
	private string _contextWindowText = string.Empty;

	[ObservableProperty]
	private string _maxOutputText = string.Empty;

	[ObservableProperty]
	private bool _supportsVision = true;   // FR.34.2: a new model starts with Image input on

	[ObservableProperty]
	private bool _supportsReasoning = true;

	[ObservableProperty]
	private bool _echoReasoning;

	[ObservableProperty]
	private bool _isExpanded;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanTest), nameof(TestText))]
	private bool _isTesting;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasTestResult))]
	private string? _testResultText;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasError))]
	private string? _errorText;

	public ApiModelRowViewModel(IReadOnlyList<ApiTierOption> tiers, ObservableCollection<string> keyOptions)
	{
		Tiers = tiers;
		KeyOptions = keyOptions;
	}

	public IReadOnlyList<ApiTierOption> Tiers { get; }

	/// <summary>The dropdown entries: the stored key names, then <see cref="Constants.ApiModelsSettings.CreateNewKeyLabel"/> (shared by every row).</summary>
	public ObservableCollection<string> KeyOptions { get; }

	public IReadOnlyList<ApiModelTypeDto> TypeOptions { get; } = [ApiModelTypeDto.Anthropic, ApiModelTypeDto.OpenAI];

	/// <summary>The id of a saved model; empty until the first save.</summary>
	public string Id { get; private set; } = string.Empty;

	/// <summary>False for a row of a model the daemon does not know yet.</summary>
	public bool IsNew => Id.Length == 0;

	/// <summary>The key of the daemon's definition is stored (shown as a hint on the row).</summary>
	[ObservableProperty]
	private bool _hasKey = true;

	/// <summary>The type, derived from the URL until the user sets it (FR.34.3).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(TypeChoice), nameof(EchoReasoningEnabled))]
	private ApiModelTypeDto _type = ApiModelTypeDto.OpenAI;

	/// <summary>True once the user picked the type; editing the URL no longer changes it.</summary>
	public bool TypeSetByUser { get; private set; }

	/// <summary>What the Type dropdown binds to: picking a value sets it by hand.</summary>
	public ApiModelTypeDto TypeChoice
	{
		get => Type;
		set
		{
			if (value == Type && TypeSetByUser)
				return;

			TypeSetByUser = true;
			Type = value;
			OnPropertyChanged(nameof(TypeChoice));
		}
	}

	public bool EchoReasoningEnabled => Type == ApiModelTypeDto.OpenAI;

	public bool IsCreateNewKey => KeyOption == Constants.ApiModelsSettings.CreateNewKeyLabel;

	public bool CanTest => !IsTesting && !IsCreateNewKey;

	/// <summary>The Test button's tooltip: the reason when the key is not stored yet (FR.34.8).</summary>
	public string TestTooltip => IsCreateNewKey ? Constants.ApiModelsSettings.TestCreateNewTooltip : Constants.ApiModelsSettings.TestTooltip;

	public string TestText => IsTesting ? Constants.ApiModelsSettings.TestRunning : "Test";

	public bool HasTestResult => !string.IsNullOrEmpty(TestResultText);

	public bool HasError => !string.IsNullOrEmpty(ErrorText);

	/// <summary>The hint under a loaded row whose key is gone (<c>hasKey: false</c>).</summary>
	public string? KeyMissingText => HasKey || IsNew || KeyOption == null ? null : string.Format(Constants.ApiModelsSettings.KeyMissingFormat, KeyOption);

	/// <summary>Raised when an edit may have changed what <see cref="IsDirty"/> says.</summary>
	public event EventHandler? Edited;

	/// <summary>Fills the row from a daemon definition and takes it as the baseline.</summary>
	public static ApiModelRowViewModel From(ApiModelDto model, IReadOnlyList<ApiTierOption> tiers, ObservableCollection<string> keyOptions)
	{
		var row = new ApiModelRowViewModel(tiers, keyOptions);
		row.Load(model);
		return row;
	}

	/// <summary>Replaces every field with the daemon's definition (also after a save) and takes it as the baseline.</summary>
	public void Load(ApiModelDto model)
	{
		Id = model.Id;
		DisplayName = model.DisplayName;
		EndpointUrl = model.EndpointUrl;
		ModelName = model.ModelName;
		KeyOption = model.ApiKeyName.Length == 0 ? null : model.ApiKeyName;
		HasKey = model.HasKey;
		Type = model.Type;
		TypeSetByUser = model.TypeSetByUser;
		Tier = Tiers.FirstOrDefault(t => t.Value == model.Tier);
		ContextWindowText = model.ContextWindow?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
		MaxOutputText = model.MaxOutputTokens?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
		SupportsVision = model.SupportsVision;
		SupportsReasoning = model.SupportsReasoning;
		EchoReasoning = model.EchoReasoning;
		OnPropertyChanged(nameof(IsNew));
		OnPropertyChanged(nameof(TypeChoice));
		OnPropertyChanged(nameof(KeyMissingText));
		ClearErrors();
		_baseline = Signature();
	}

	/// <summary>True for a new row, and for a loaded one the user changed (an invalid entry counts as a change).</summary>
	public bool IsDirty => IsNew || Signature() != _baseline;

	/// <summary>The definition to send; <paramref name="keyName"/> replaces the dropdown choice (the name the user gave in the key dialog).</summary>
	public ApiModelDto ToDto(string? keyName = null) => new(
		Id,
		DisplayName.Trim(),
		EndpointUrl.Trim(),
		ModelName.Trim(),
		keyName ?? (IsCreateNewKey ? string.Empty : KeyOption ?? string.Empty),
		Type,
		TypeSetByUser,
		Tier?.Value,
		ParseInt(ContextWindowText),
		ParseInt(MaxOutputText),
		SupportsVision,
		SupportsReasoning,
		EchoReasoningEnabled && EchoReasoning,
		HasKey);

	/// <summary>Checks every field like the daemon does (FR.34.2); fills the row's messages. <paramref name="otherNames"/> are the display names of the other rows.</summary>
	/// <returns>True when the row is valid.</returns>
	public bool Validate(IEnumerable<string> otherNames)
	{
		ClearErrors();
		var name = DisplayName.Trim();
		if (name.Length < ApiModelRuleConstants.MinDisplayNameLength || name.Length > ApiModelRuleConstants.MaxDisplayNameLength)
			Fail("displayName", ApiModelRuleConstants.DisplayNameRequiredMessage);
		else if (otherNames.Any(o => string.Equals(o.Trim(), name, StringComparison.OrdinalIgnoreCase)))
			Fail("displayName", ApiModelRuleConstants.DisplayNameDuplicateMessage);

		if (!ApiEndpointResolver.TryValidateUrl(EndpointUrl, out var urlError))
			Fail("endpointUrl", urlError!);
		if (ModelName.Trim().Length == 0)
			Fail("modelName", ApiModelRuleConstants.ModelNameRequiredMessage);
		if (string.IsNullOrEmpty(KeyOption))
			Fail("apiKeyName", ApiModelRuleConstants.ApiKeyNameRequiredMessage);
		if (Tier == null)
			Fail("tier", ApiModelRuleConstants.TierRequiredMessage);

		if (ContextWindowText.Trim().Length > 0 && !(ParseInt(ContextWindowText) is { } window && window >= ApiModelRuleConstants.MinContextWindow && window <= ApiModelRuleConstants.MaxContextWindow))
			Fail("contextWindow", ApiModelRuleConstants.ContextWindowRangeMessage);
		if (MaxOutputText.Trim().Length > 0 && !(ParseInt(MaxOutputText) is { } output && output >= ApiModelRuleConstants.MinMaxOutputTokens && output <= ApiModelRuleConstants.MaxMaxOutputTokens))
			Fail("maxOutputTokens", ApiModelRuleConstants.MaxOutputTokensRangeMessage);

		ErrorText = _fieldErrors.Count == 0 ? null : string.Join(Environment.NewLine, _fieldErrors.Values);
		if (_fieldErrors.Count > 0)
			IsExpanded |= _fieldErrors.ContainsKey("tier") || _fieldErrors.ContainsKey("contextWindow") || _fieldErrors.ContainsKey("maxOutputTokens");
		return _fieldErrors.Count == 0;
	}

	/// <summary>The message of one field (the daemon's member name, camel case), or null.</summary>
	public string? ErrorFor(string member) => _fieldErrors.GetValueOrDefault(member);

	/// <summary>Shows a daemon refusal under the row (a failed save).</summary>
	public void ShowError(string message) => ErrorText = message;

	public void ClearErrors()
	{
		_fieldErrors.Clear();
		ErrorText = null;
	}

	/// <summary>The model was saved: this row now stands for the stored definition.</summary>
	public void MarkSaved(ApiModelDto saved) => Load(saved);

	private void Fail(string member, string message) => _fieldErrors[member] = message;

	private static int? ParseInt(string text) =>
		int.TryParse(text.Trim().Replace(",", string.Empty), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;

	/// <summary>Everything the user can edit, as one string (the dirty check).</summary>
	private string Signature() => string.Join(
		"\u001f",
		Id, DisplayName, EndpointUrl, ModelName, KeyOption ?? "\0", Type, TypeSetByUser, Tier?.Value.ToString() ?? "\0",
		ContextWindowText.Trim(), MaxOutputText.Trim(), SupportsVision, SupportsReasoning, EchoReasoningEnabled && EchoReasoning);

	partial void OnEndpointUrlChanged(string value)
	{
		if (!TypeSetByUser)
			Type = ApiEndpointResolver.DetectType(value) == ApiModelType.Anthropic ? ApiModelTypeDto.Anthropic : ApiModelTypeDto.OpenAI;

		RaiseEdited();
	}

	partial void OnDisplayNameChanged(string value) => RaiseEdited();

	partial void OnModelNameChanged(string value) => RaiseEdited();

	partial void OnKeyOptionChanged(string? value)
	{
		OnPropertyChanged(nameof(KeyMissingText));
		RaiseEdited();
	}

	partial void OnTierChanged(ApiTierOption? value) => RaiseEdited();

	partial void OnContextWindowTextChanged(string value) => RaiseEdited();

	partial void OnMaxOutputTextChanged(string value) => RaiseEdited();

	partial void OnSupportsVisionChanged(bool value) => RaiseEdited();

	partial void OnSupportsReasoningChanged(bool value) => RaiseEdited();

	partial void OnEchoReasoningChanged(bool value) => RaiseEdited();

	partial void OnTypeChanged(ApiModelTypeDto value) => RaiseEdited();

	partial void OnHasKeyChanged(bool value) => OnPropertyChanged(nameof(KeyMissingText));

	private void RaiseEdited() => Edited?.Invoke(this, EventArgs.Empty);
}

/// <summary>One stored key of the list under the rows (FR.34.6): its name and the models that use it.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiKeyRowViewModel(string name, IReadOnlyList<string> usedByNames) : ObservableObject
{
	public string Name { get; } = name;

	public string UsedByText => usedByNames.Count == 0
		? Constants.ApiModelsSettings.KeyNotUsed
		: string.Format(Constants.ApiModelsSettings.KeyUsedByFormat, string.Join(", ", usedByNames));
}
