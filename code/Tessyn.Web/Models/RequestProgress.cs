using System.Text.Json;

namespace Tessyn.Web.Models;

/// <summary>State of one mutating browser request: the 202 answer, the <c>request.progress</c> event and <c>GET /api/requests/{id}</c> all use this shape.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record RequestProgress(string RequestId, string State, int Attempt, int MaxAttempts, JsonElement? Result = null, JsonRpcErrorBody? Error = null);
