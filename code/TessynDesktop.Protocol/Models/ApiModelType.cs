namespace TessynDesktop.Models;

/// <summary>The protocol an API model's endpoint speaks (FR.34.3).</summary>
/// <remarks>Created by Claude</remarks>
public enum ApiModelType
{
	/// <summary>Anthropic Messages: the gateway forwards (FR.34.15).</summary>
	Anthropic,

	/// <summary>OpenAI Chat Completions: the gateway translates (FR.34.16).</summary>
	OpenAI,
}
