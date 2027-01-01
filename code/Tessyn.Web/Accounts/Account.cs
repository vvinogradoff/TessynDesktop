namespace Tessyn.Web.Accounts;

/// <summary>
/// One person's Tessyn Web account as kept in the accounts file. Secrets are only kept as hashes.
/// Immutable: a change is a new record, stored through <see cref="AccountStore.Update"/>.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed record Account
{
	/// <summary>Random, never reused: a new account with the same address is a different account.</summary>
	public required string Id { get; init; }

	/// <summary>The address as the person typed it (trimmed). Compared by <see cref="EmailAddress.Key"/>.</summary>
	public required string Email { get; init; }

	/// <summary>What the person calls themselves. Free text from a stranger: shown to the administrator and the person, never put into a mail to an unconfirmed address.</summary>
	public required string Name { get; init; }

	public required AccountStatus Status { get; init; }

	public bool IsAdmin { get; init; }

	/// <summary>Null until the person has chosen a password.</summary>
	public string? PasswordHash { get; init; }

	/// <summary>Random part of the session stamp: a new value signs the account out on every device.</summary>
	public required string Epoch { get; init; }

	/// <summary>SHA-256 (lower-case hex) of the token the account's desktop presents.</summary>
	public string? LinkTokenSha256 { get; init; }

	public DateTimeOffset? LinkTokenCreatedUtc { get; init; }

	/// <summary>SHA-256 (lower-case hex) of the one open mail link; a new link replaces the old one.</summary>
	public string? MailTokenSha256 { get; init; }

	public MailTokenPurpose? MailTokenPurpose { get; init; }

	public DateTimeOffset? MailTokenExpiresUtc { get; init; }

	public required DateTimeOffset CreatedUtc { get; init; }

	public DateTimeOffset? ConfirmedUtc { get; init; }

	/// <summary>When the administrator was told that this account waits for approval; null = not yet (the mail is sent again after a restart).</summary>
	public DateTimeOffset? AdminNotifiedUtc { get; init; }

	/// <summary>When the administrator last approved, rejected or suspended the account.</summary>
	public DateTimeOffset? DecidedUtc { get; init; }

	public DateTimeOffset? LastSignInUtc { get; init; }
}
