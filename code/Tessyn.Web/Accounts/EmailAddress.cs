namespace Tessyn.Web.Accounts;

/// <summary>
/// An email address that is safe to store, compare and write into a mail header. Deliberately stricter than the standard: plain ASCII, no quoted
/// local part, no comments, a host name with at least one dot. Whether the mailbox exists is decided by the confirmation mail.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed record EmailAddress
{
	private const int MaxLength = 254;
	private const int MaxLocalLength = 64;
	private const int MaxLabelLength = 63;
	private const string LocalSpecials = "!#$%&'*+/=?^_`{|}~-.";

	private EmailAddress(string value)
	{
		Value = value;
		Key = KeyOf(value);
	}

	/// <summary>The address as typed, without surrounding white space.</summary>
	public string Value { get; }

	/// <summary>What two spellings of one address have in common.</summary>
	public string Key { get; }

	public static string KeyOf(string address)
	{
		return address.Trim().ToLowerInvariant();
	}

	/// <summary>Null when the text is not an address this server accepts.</summary>
	public static EmailAddress? TryParse(string? text)
	{
		var value = text?.Trim() ?? string.Empty;
		if (value.Length is 0 or > MaxLength)
			return null;

		var at = value.IndexOf('@');
		if (at <= 0 || at != value.LastIndexOf('@'))
			return null;

		return IsLocalPart(value[..at]) && IsHostName(value[(at + 1)..]) ? new EmailAddress(value) : null;
	}

	private static bool IsLocalPart(string local)
	{
		return local.Length <= MaxLocalLength
			&& !local.StartsWith('.')
			&& !local.EndsWith('.')
			&& !local.Contains("..", StringComparison.Ordinal)
			&& local.All(c => char.IsAsciiLetterOrDigit(c) || LocalSpecials.Contains(c));
	}

	private static bool IsHostName(string host)
	{
		var labels = host.Split('.');
		return labels.Length >= 2 && labels.All(IsLabel) && labels[^1].Length >= 2 && !labels[^1].All(char.IsAsciiDigit);
	}

	private static bool IsLabel(string label)
	{
		return label.Length is > 0 and <= MaxLabelLength
			&& !label.StartsWith('-')
			&& !label.EndsWith('-')
			&& label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
	}
}
