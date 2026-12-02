namespace TessynDesktop.Models;

/// <summary>A hosted model the User defined in Settings > API Models (FR.34.2). Holds no key value, only the key's name.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiModelDefinition
{
	/// <summary><c>api:&lt;slug&gt;</c>. Never changes after creation.</summary>
	public string Id { get; set; } = string.Empty;

	public string DisplayName { get; set; } = string.Empty;

	/// <summary>The URL as pasted (FR.34.3).</summary>
	public string EndpointUrl { get; set; } = string.Empty;

	/// <summary>The model id the provider expects.</summary>
	public string ModelName { get; set; } = string.Empty;

	/// <summary>Name of a key in the API key store (FR.34.4).</summary>
	public string ApiKeyName { get; set; } = string.Empty;

	public ApiModelType Type { get; set; }

	/// <summary>True once the User set <see cref="Type"/> by hand; the URL then no longer changes it (FR.34.3).</summary>
	public bool TypeSetByUser { get; set; }

	/// <summary>Orchestration tier 0-4 (FR.34.20). Required on save; null only for an unsaved draft.</summary>
	public int? Tier { get; set; }

	public int? ContextWindow { get; set; }
	public int? MaxOutputTokens { get; set; }
	/// <summary>Image input (FR.34.2): default on. False makes the translator send a text placeholder for every image.</summary>
	public bool SupportsVision { get; set; } = true;
	public bool SupportsReasoning { get; set; } = true;

	/// <summary>Only for <see cref="ApiModelType.OpenAI"/> (FR.34.16).</summary>
	public bool EchoReasoning { get; set; }

	public ApiModelDefinition Clone() => (ApiModelDefinition)MemberwiseClone();
}
