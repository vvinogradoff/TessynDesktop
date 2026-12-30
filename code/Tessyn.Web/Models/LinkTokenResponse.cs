namespace Tessyn.Web.Models;

/// <summary>A new link token. This answer is the only place it ever appears.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record LinkTokenResponse(string Token, string Url, DateTimeOffset CreatedUtc);
