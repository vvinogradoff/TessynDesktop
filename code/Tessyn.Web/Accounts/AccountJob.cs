namespace Tessyn.Web.Accounts;

/// <summary>An accepted registration or password request. <paramref name="Name"/> only comes with a registration.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record AccountJob(AccountJobKind Kind, EmailAddress Email, string? Name = null);
