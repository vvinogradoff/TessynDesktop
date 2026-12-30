namespace Tessyn.Web.Tests.Support;

/// <summary>An account made by a test, with the secrets the server itself only keeps as hashes.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record TestAccount(string Id, string Email, string Password, string LinkToken);
