using System;
using System.Collections.Generic;
using System.Linq;
using TessynDesktop.Models;

namespace TessynDesktop.Services.ApiModels;

/// <summary>Reads and writes <c>AppSettingsModel.ApiModels</c> under <see cref="IAppSettingsService.SyncRoot"/>, then saves the settings (ISSUE.008).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiModelRegistry : IApiModelRegistry
{
	private readonly IAppSettingsService _settings;
	private readonly IApiKeyStore _keys;

	/// <summary>Ids that existed or were deleted during this process: never handed out again (FR.34.2).</summary>
	private readonly HashSet<string> _retiredIds = new(StringComparer.OrdinalIgnoreCase);

	public event EventHandler? Changed;

	public ApiModelRegistry(IAppSettingsService settings, IApiKeyStore keys)
	{
		_settings = settings;
		_keys = keys;
	}

	public IReadOnlyList<ApiModelDefinition> GetAll()
	{
		lock (_settings.SyncRoot)
			return _settings.Settings.ApiModels.Select(m => m.Clone()).ToList();
	}

	public ApiModelDefinition? Find(string? id)
	{
		if (string.IsNullOrWhiteSpace(id))
			return null;
		lock (_settings.SyncRoot)
			return FindStored(id)?.Clone();
	}

	public bool HasKey(ApiModelDefinition model) => _keys.Exists(model.ApiKeyName);

	public IReadOnlyList<ApiModelDefinition> UsingKey(string keyName)
	{
		lock (_settings.SyncRoot)
			return _settings.Settings.ApiModels
				.Where(m => string.Equals(m.ApiKeyName, keyName, StringComparison.OrdinalIgnoreCase))
				.Select(m => m.Clone()).ToList();
	}

	public ApiModelDefinition Save(ApiModelDefinition model)
	{
		ArgumentNullException.ThrowIfNull(model);
		var candidate = model.Clone();
		candidate.DisplayName = (candidate.DisplayName ?? string.Empty).Trim();
		candidate.EndpointUrl = (candidate.EndpointUrl ?? string.Empty).Trim();
		candidate.ModelName = (candidate.ModelName ?? string.Empty).Trim();
		candidate.ApiKeyName = (candidate.ApiKeyName ?? string.Empty).Trim();
		if (candidate.Type != ApiModelType.OpenAI)
			candidate.EchoReasoning = false; // only meaningful for Type OpenAI (FR.34.2)

		ApiModelDefinition saved;
		lock (_settings.SyncRoot)
		{
			var list = _settings.Settings.ApiModels;
			var creating = string.IsNullOrWhiteSpace(candidate.Id);
			var existing = creating ? null : FindStored(candidate.Id);
			if (!creating && existing is null)
				throw new ApiModelValidationException(nameof(ApiModelDefinition.Id), Constants.ApiModels.UnknownIdMessage);

			Validate(candidate, list, existing);

			if (existing is null)
			{
				candidate.Id = NewId(candidate.DisplayName, list);
				_retiredIds.Add(candidate.Id);
				list.Add(candidate);
				saved = candidate;
			}
			else
			{
				candidate.Id = existing.Id; // never changes
				var index = list.IndexOf(existing);
				list[index] = candidate;
				saved = candidate;
			}

			_settings.Save();
			saved = saved.Clone();
		}

		Changed?.Invoke(this, EventArgs.Empty);
		return saved;
	}

	public bool Delete(string id)
	{
		if (string.IsNullOrWhiteSpace(id))
			return false;
		lock (_settings.SyncRoot)
		{
			var existing = FindStored(id);
			if (existing is null)
				return false;
			_retiredIds.Add(existing.Id);
			_settings.Settings.ApiModels.Remove(existing);
			_settings.Save();
		}

		Changed?.Invoke(this, EventArgs.Empty);
		return true;
	}

	/// <summary>Call under the settings lock.</summary>
	private ApiModelDefinition? FindStored(string id)
		=> _settings.Settings.ApiModels.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

	/// <summary>Call under the settings lock.</summary>
	private string NewId(string displayName, List<ApiModelDefinition> list)
	{
		var slug = ApiModelIds.MakeSlug(displayName);
		var id = Constants.ApiModels.IdPrefix + slug;
		for (var n = 2; IsTaken(id, list); n++)
			id = Constants.ApiModels.IdPrefix + slug + "-" + n;
		return id;
	}

	private bool IsTaken(string id, List<ApiModelDefinition> list)
		=> _retiredIds.Contains(id) || list.Any(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

	private static void Validate(ApiModelDefinition m, List<ApiModelDefinition> list, ApiModelDefinition? existing)
	{
		var c = Constants.ApiModels.MaxDisplayNameLength;
		if (m.DisplayName.Length < Constants.ApiModels.MinDisplayNameLength || m.DisplayName.Length > c)
			throw new ApiModelValidationException(nameof(ApiModelDefinition.DisplayName), Constants.ApiModels.DisplayNameRequiredMessage);
		if (list.Any(o => !ReferenceEquals(o, existing) && string.Equals(o.DisplayName, m.DisplayName, StringComparison.OrdinalIgnoreCase)))
			throw new ApiModelValidationException(nameof(ApiModelDefinition.DisplayName), Constants.ApiModels.DisplayNameDuplicateMessage);

		if (!ApiEndpointResolver.TryValidateUrl(m.EndpointUrl, out var urlError))
			throw new ApiModelValidationException(nameof(ApiModelDefinition.EndpointUrl), urlError ?? Constants.ApiModels.UrlNotAbsoluteMessage);

		if (m.ModelName.Length == 0)
			throw new ApiModelValidationException(nameof(ApiModelDefinition.ModelName), Constants.ApiModels.ModelNameRequiredMessage);

		if (!ApiKeyRules.IsValidName(m.ApiKeyName))
			throw new ApiModelValidationException(nameof(ApiModelDefinition.ApiKeyName),
				m.ApiKeyName.Length == 0 ? Constants.ApiModels.ApiKeyNameRequiredMessage : Constants.ApiModels.KeyNameInvalidMessage);

		if (!Enum.IsDefined(m.Type))
			throw new ApiModelValidationException(nameof(ApiModelDefinition.Type), "The type must be Anthropic or OpenAI.");

		if (m.Tier is null || m.Tier < Constants.ApiModels.MinTier || m.Tier > Constants.ApiModels.MaxTier)
			throw new ApiModelValidationException(nameof(ApiModelDefinition.Tier), Constants.ApiModels.TierRequiredMessage);

		if (m.ContextWindow is { } cw && (cw < Constants.ApiModels.MinContextWindow || cw > Constants.ApiModels.MaxContextWindow))
			throw new ApiModelValidationException(nameof(ApiModelDefinition.ContextWindow), Constants.ApiModels.ContextWindowRangeMessage);

		if (m.MaxOutputTokens is { } mo && (mo < Constants.ApiModels.MinMaxOutputTokens || mo > Constants.ApiModels.MaxMaxOutputTokens))
			throw new ApiModelValidationException(nameof(ApiModelDefinition.MaxOutputTokens), Constants.ApiModels.MaxOutputTokensRangeMessage);
	}
}
