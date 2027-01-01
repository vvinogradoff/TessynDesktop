namespace Tessyn.Web.Accounts;

/// <summary>What a mailed link did. <paramref name="Account"/> is set when it worked: the account with its new password.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record SetPasswordResult(SetPasswordOutcome Outcome, Account? Account = null);
