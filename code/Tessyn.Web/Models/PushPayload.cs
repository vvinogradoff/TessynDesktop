namespace Tessyn.Web.Models;

/// <summary>The JSON the service worker's <c>push</c> handler reads.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record PushPayload(string Title, string Body, string Tag, PushPayloadData Data);
