using System.Text.Json.Nodes;

namespace TessynDesktop.Services.ApiModels;

/// <summary>A shortened Anthropic request (FR.34.34).</summary>
/// <param name="Body">The shortened request.</param>
/// <param name="DroppedMessages">How many messages were left out.</param>
/// <param name="EstimatedTokens">The estimate of the shortened request.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ApiShrinkResult(JsonObject Body, int DroppedMessages, int EstimatedTokens);
