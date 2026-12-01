using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// The one place that turns a resolved model into the route of the CLI (FR.34.10). It replaces the three Ollama-only copies of that
/// decision (the interactive turn settings, the headless turn, compaction).
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface IModelRouteResolver
{
	/// <summary>
	/// Resolves <paramref name="modelId"/>. An <c>api:</c> id is looked up in the API model registry (not the catalog). Other ids use
	/// <paramref name="knownInfo"/> or the catalog, case-insensitively. A route that cannot be built (an API model that is gone,
	/// without a stored key, or no listener) comes back with an <see cref="ModelRouteResolution.Error"/> (FR.34.23): the turn is refused.
	/// </summary>
	ModelRouteResolution Resolve(string? modelId, ClaudeModelInfo? knownInfo = null);
}

/// <summary>The outcome of <see cref="IModelRouteResolver.Resolve"/>.</summary>
/// <param name="Route">The route; null when <paramref name="Error"/> is set.</param>
/// <param name="ModelInfo">The catalog entry of the model when it has one (an API model may have none).</param>
/// <param name="DisableTools">True for a local model without tool support (<c>--tools ""</c>, no MCP config).</param>
/// <param name="Error">The refusal text; null when the route was built.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ModelRouteResolution(ModelRoute? Route, ClaudeModelInfo? ModelInfo, bool DisableTools, string? Error = null)
{
	/// <summary>True when the route was built.</summary>
	public bool IsResolved => Error == null && Route != null;
}
