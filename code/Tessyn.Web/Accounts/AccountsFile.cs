namespace Tessyn.Web.Accounts;

/// <summary>Content of the accounts file.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record AccountsFile(int Version, IReadOnlyList<Account> Accounts);
