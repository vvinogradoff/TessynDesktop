using System.Text;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.Client;

/// <summary>
/// The rules the Settings tab "API Models" checks before it sends anything (FR.34.6, FR.34.2, FR.34.3, FR.34.4). The WPF client reaches the daemon only through this library, never
/// Core, so these pure rules are a second implementation of <c>ApiEndpointResolver</c> and <c>ApiKeyRules</c> in Core; the daemon checks everything again (<c>-32602</c>). A parity
/// test in <c>TessynDesktop.Tests</c> runs both implementations over the same inputs so they cannot drift.
/// </summary>
public static class ApiModelInputRules
{
	public const int MaxKeyNameLength = 64;
	public const int MaxKeyValueLength = 8192;
	public const int MinDisplayNameLength = 1;
	public const int MaxDisplayNameLength = 60;
	public const int MinContextWindow = 1_000;
	public const int MaxContextWindow = 10_000_000;
	public const int MinMaxOutputTokens = 1;
	public const int MaxMaxOutputTokens = 1_000_000;
	public const int MinTier = 0;
	public const int MaxTier = 4;

	public const string KeyNameInvalidMessage = "A key name is 1-64 characters: letters, digits, space, '.', '_' or '-', with no leading or trailing space.";
	public const string KeyValueInvalidMessage = "A key value is required, at most 8192 characters, with no line breaks.";
	public const string KeyNameTakenMessage = "A key with this name already exists.";
	public const string UrlRequiredMessage = "The endpoint URL is required.";
	public const string UrlNotAbsoluteMessage = "The endpoint URL must be an absolute URL.";
	public const string UrlSchemeMessage = "The endpoint URL must use https (http is allowed only for localhost, 127.0.0.1 and ::1).";
	public const string DisplayNameRequiredMessage = "The display name is required, 1-60 characters.";
	public const string DisplayNameDuplicateMessage = "Another API model already has this display name.";
	public const string ModelNameRequiredMessage = "The model name is required.";
	public const string ApiKeyRequiredMessage = "An API key is required.";
	public const string TierRequiredMessage = "The orchestration tier is required (0-4).";
	public const string ContextWindowRangeMessage = "The context window must be between 1,000 and 10,000,000 tokens.";
	public const string MaxOutputTokensRangeMessage = "The max output tokens must be between 1 and 1,000,000.";

	private static readonly string[] LoopbackHosts = ["localhost", "127.0.0.1", "::1"];
	private static readonly char[] LineBreaks = ['\r', '\n'];

	/// <summary>The type the URL table of FR.34.3 gives: Anthropic only for <c>/v1/messages</c> or <c>/anthropic</c> (a trailing <c>/</c> ignored), else OpenAI.</summary>
	public static ApiModelTypeDto DetectType(string? pastedUrl)
	{
		var url = (pastedUrl ?? string.Empty).Trim().TrimEnd('/');
		if (EndsWith(url, "/chat/completions"))
			return ApiModelTypeDto.OpenAI;
		return EndsWith(url, "/v1/messages") || EndsWith(url, "/anthropic") ? ApiModelTypeDto.Anthropic : ApiModelTypeDto.OpenAI;
	}

	/// <summary>https, or http only for localhost, 127.0.0.1 and ::1 (FR.34.2); null when the URL is fine.</summary>
	public static string? ValidateUrl(string? url)
	{
		var text = (url ?? string.Empty).Trim();
		if (text.Length == 0)
			return UrlRequiredMessage;
		if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
			return UrlNotAbsoluteMessage;
		if (uri.Scheme == Uri.UriSchemeHttps)
			return null;
		if (uri.Scheme == Uri.UriSchemeHttp)
		{
			var host = uri.Host.Trim('[', ']');
			if (LoopbackHosts.Any(h => string.Equals(host, h, StringComparison.OrdinalIgnoreCase)))
				return null;
		}

		return UrlSchemeMessage;
	}

	/// <summary>1-64 characters from letters, digits, space, '.', '_', '-'; no leading or trailing space.</summary>
	public static bool IsValidKeyName(string? name)
	{
		if (string.IsNullOrEmpty(name) || name.Length > MaxKeyNameLength || name[0] == ' ' || name[^1] == ' ')
			return false;

		return name.All(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == ' ' || c == '.' || c == '_' || c == '-');
	}

	/// <summary>The value as stored: trimmed of surrounding spaces and line breaks.</summary>
	public static string NormalizeKeyValue(string? value) => (value ?? string.Empty).Trim();

	/// <summary>Non-empty, at most 8,192 characters, no line breaks (tested on the trimmed value).</summary>
	public static bool IsValidKeyValue(string? trimmedValue) =>
		!string.IsNullOrEmpty(trimmedValue) && trimmedValue.Length <= MaxKeyValueLength && trimmedValue.IndexOfAny(LineBreaks) < 0;

	/// <summary>A key name for the pasted URL's host, for example openrouter.ai gives <c>openrouter</c>. Always a valid name.</summary>
	public static string SuggestKeyName(string? pastedUrl)
	{
		const string fallback = "api-key";
		var text = (pastedUrl ?? string.Empty).Trim();
		if (!text.Contains("://", StringComparison.Ordinal))
			text = "https://" + text;
		if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
			return fallback;

		var host = uri.Host.Trim('[', ']').ToLowerInvariant();
		string candidate;
		if (uri.HostNameType != UriHostNameType.Dns)
		{
			candidate = host;
		}
		else
		{
			var labels = new List<string>(host.Split('.', StringSplitOptions.RemoveEmptyEntries));
			while (labels.Count > 1 && (labels[0] == "www" || labels[0] == "api"))
				labels.RemoveAt(0);
			candidate = labels.Count >= 2 ? labels[^2] : (labels.Count == 1 ? labels[0] : fallback);
		}

		var sb = new StringBuilder();
		foreach (var c in candidate)
			sb.Append(char.IsAsciiLetterOrDigit(c) || c == '.' || c == '_' || c == '-' ? c : '-');
		var name = sb.ToString().Trim('-', ' ');
		if (name.Length > MaxKeyNameLength)
			name = name[..MaxKeyNameLength].TrimEnd('-', '.');
		return IsValidKeyName(name) ? name : fallback;
	}

	private static bool EndsWith(string url, string suffix) => url.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
}
