namespace Tessyn.Web.Models;

/// <summary>The public VAPID key, URL-safe base64, as <c>applicationServerKey</c>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record PushKeyResponse(string PublicKey);
