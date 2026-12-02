using System;
using System.Collections.Generic;
using TessynDesktop.Models;

namespace TessynDesktop.Services.ApiModels;

/// <summary>The single owner of <c>AppSettingsModel.ApiModels</c> (FR.34.2, FR.34.4). Every result is a clone.</summary>
/// <remarks>Created by Claude</remarks>
public interface IApiModelRegistry
{
	IReadOnlyList<ApiModelDefinition> GetAll();

	/// <summary>Case-insensitive on the id; null when the id is null, empty or unknown.</summary>
	ApiModelDefinition? Find(string? id);

	/// <summary>True when the model's key name is in the key store.</summary>
	bool HasKey(ApiModelDefinition model);

	/// <summary>The models whose <c>ApiKeyName</c> is <paramref name="keyName"/> (case-insensitive).</summary>
	IReadOnlyList<ApiModelDefinition> UsingKey(string keyName);

	/// <summary>Creates (empty Id) or updates (by Id) a definition and returns the stored clone. Throws <see cref="ApiModelValidationException"/>. Does not check that the key exists.</summary>
	ApiModelDefinition Save(ApiModelDefinition model);

	/// <summary>Deletes a model; false when the id is unknown. The id is never reused in this process.</summary>
	bool Delete(string id);

	/// <summary>Raised after every save or delete, outside the settings lock.</summary>
	event EventHandler? Changed;
}
