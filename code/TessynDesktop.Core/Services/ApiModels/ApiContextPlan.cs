using System.Text.Json.Nodes;

namespace TessynDesktop.Services.ApiModels;

/// <summary>What the gateway sends for one <c>/v1/messages</c> request, as prepared by <see cref="ApiContextGuard"/> (FR.34.34).</summary>
/// <param name="Body">The body to send: the CLI's, or a shortened one when the turn was shortened before.</param>
/// <param name="Request">The CLI's request, parsed; null when it is not a JSON object or the request has no session.</param>
/// <param name="TurnKey">The turn the request belongs to (its last user message without a tool result); null without a session.</param>
/// <param name="EstimatedTokens">The estimate of the CLI's request.</param>
/// <param name="CanRetry">True while the turn has not used its one retry.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ApiContextPlan(byte[] Body, JsonObject? Request, string? TurnKey, double EstimatedTokens, bool CanRetry)
{
	/// <summary>The plan of a request the guard does not touch (count_tokens, the Test button, a body that is not JSON).</summary>
	public static ApiContextPlan PassThrough(byte[] body) => new(body, null, null, 0, false);
}
