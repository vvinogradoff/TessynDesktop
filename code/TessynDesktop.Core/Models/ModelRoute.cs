using System;

namespace TessynDesktop.Models;

/// <summary>Where the <c>claude</c> CLI sends its requests for a model (FR.34.10).</summary>
/// <remarks>Created by Claude</remarks>
public enum ModelRouteKind
{
	/// <summary>Anthropic, through the session's profile (the default).</summary>
	Anthropic,

	/// <summary>A local Ollama instance (FR.12.14).</summary>
	Ollama,

	/// <summary>An API model through the daemon gateway (FR.34).</summary>
	Api,
}

/// <summary>
/// The route of one model for the CLI (FR.34.10): one value for every way the CLI is launched. It carries what is known when the model
/// is resolved. The gateway base URL (the listener's live port) and the gateway token are produced at spawn time by the launcher, so
/// they are not part of the route and do not take part in its equality.
/// Two routes are equal when a process started on one would serve the other: same kind, same Ollama URL, same API model definition
/// (every member, so a changed definition of the same model is a different route, FR.34.13).
/// </summary>
/// <param name="Kind">The route kind.</param>
/// <param name="OllamaBaseUrl">The Ollama base URL; only for <see cref="ModelRouteKind.Ollama"/>.</param>
/// <param name="Api">A copy of the API model definition; only for <see cref="ModelRouteKind.Api"/>. Never holds a key value.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ModelRoute(ModelRouteKind Kind, string? OllamaBaseUrl = null, ApiModelDefinition? Api = null)
{
	/// <summary>The Anthropic route (no members).</summary>
	public static ModelRoute Anthropic { get; } = new(ModelRouteKind.Anthropic);

	/// <summary>A route to Ollama.</summary>
	public static ModelRoute ForOllama(string baseUrl) => new(ModelRouteKind.Ollama, baseUrl);

	/// <summary>A route to an API model; the definition is copied.</summary>
	public static ModelRoute ForApi(ApiModelDefinition model) => new(ModelRouteKind.Api, null, model.Clone());

	/// <summary>True for an API model route.</summary>
	public bool IsApi => Kind == ModelRouteKind.Api;

	/// <inheritdoc />
	public bool Equals(ModelRoute? other)
	{
		if (other is null)
			return false;
		if (ReferenceEquals(this, other))
			return true;
		if (Kind != other.Kind)
			return false;

		return Kind switch
		{
			ModelRouteKind.Ollama => string.Equals(Normalize(OllamaBaseUrl), Normalize(other.OllamaBaseUrl), StringComparison.OrdinalIgnoreCase),
			ModelRouteKind.Api    => SameDefinition(Api, other.Api),
			_                     => true,
		};
	}

	/// <inheritdoc />
	public override int GetHashCode() => Kind switch
	{
		ModelRouteKind.Ollama => HashCode.Combine(Kind, Normalize(OllamaBaseUrl)?.ToLowerInvariant()),
		ModelRouteKind.Api    => HashCode.Combine(Kind, Api?.Id?.ToLowerInvariant(), Api?.ModelName, Api?.EndpointUrl),
		_                     => (int)Kind,
	};

	private static string? Normalize(string? url) => url?.TrimEnd('/');

	private static bool SameDefinition(ApiModelDefinition? a, ApiModelDefinition? b)
	{
		if (a is null || b is null)
			return a is null && b is null;

		return string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase)
			&& a.DisplayName == b.DisplayName
			&& a.EndpointUrl == b.EndpointUrl
			&& a.ModelName == b.ModelName
			&& a.ApiKeyName == b.ApiKeyName
			&& a.Type == b.Type
			&& a.TypeSetByUser == b.TypeSetByUser
			&& a.Tier == b.Tier
			&& a.ContextWindow == b.ContextWindow
			&& a.MaxOutputTokens == b.MaxOutputTokens
			&& a.SupportsVision == b.SupportsVision
			&& a.SupportsReasoning == b.SupportsReasoning
			&& a.EchoReasoning == b.EchoReasoning;
	}
}
