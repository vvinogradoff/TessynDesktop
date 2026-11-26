namespace Tessyn.Web.Models;

/// <summary>The VAPID key pair, URL-safe base64.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record VapidKeyPair(string PublicKey, string PrivateKey);
