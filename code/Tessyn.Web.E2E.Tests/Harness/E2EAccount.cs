namespace Tessyn.Web.E2E.Tests.Harness;

/// <summary>A further account on the test server, with the secrets the server itself only keeps as hashes.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record E2EAccount(string Email, string Password, string LinkToken);
