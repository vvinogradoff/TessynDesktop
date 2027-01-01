using System.Text.Json;

namespace Tessyn.Web.Link;

/// <summary>What one browser call needs after its body has been read: copies of just these parts, not the whole parsed body.</summary>
/// <param name="Delivered">A mutating call with a request id: accepted at once and delivered in the background.</param>
/// <param name="Rejection">Set when the call is answered without going to the desktop; the rest is then unused.</param>
/// <remarks>Created by Claude</remarks>
public sealed record RpcCall(JsonElement Id, string Method, JsonElement? Params, bool Delivered, string? RequestId, string? Rejection = null)
{
	public static RpcCall Rejected(string answer) => new(default, string.Empty, null, false, null, answer);
}
