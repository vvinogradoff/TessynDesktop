namespace Tessyn.Web.Models;

/// <summary>A browser's push subscription as kept in the state file. An entry without an account dates from before there were accounts.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record StoredPushSubscription(string Endpoint, string P256dh, string Auth, DateTimeOffset CreatedUtc, string? AccountId = null);
