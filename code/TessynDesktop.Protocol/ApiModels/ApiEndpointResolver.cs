using System;
using System.Collections.Generic;
using System.Text;
using TessynDesktop.Models;

namespace TessynDesktop.Services.ApiModels;

/// <summary>Derives the endpoint type and the URL to call from the pasted URL (FR.34.3). Pure; no provider is special-cased.</summary>
/// <remarks>Created by Claude</remarks>
public static class ApiEndpointResolver
{
	private static readonly char[] PathStarts = ['/', '?', '#'];

	private enum Row { ChatCompletions, AnthropicMessages, AnthropicBase, OllamaNative, V1, BareHost, Other }

	/// <summary>The type the table gives for the pasted URL.</summary>
	public static ApiModelType DetectType(string pastedUrl)
		=> Detected(Classify(Normalize(pastedUrl)));

	/// <summary>The URL to call for <paramref name="type"/>, which may be the detected type or one forced by the User. Throws <see cref="ArgumentException"/> when the URL is not absolute.</summary>
	public static ApiEndpoint Resolve(string pastedUrl, ApiModelType type)
	{
		var url = Normalize(pastedUrl);
		var row = Classify(url);

		string result;
		if (type == ApiModelType.Anthropic)
		{
			result = row switch
			{
				Row.AnthropicMessages => Strip(url, ApiModelRuleConstants.AnthropicMessagesPath),
				Row.AnthropicBase => url,
				// Forced: the URL without a trailing /chat/completions, /v1/messages or /v1.
				_ => StripFirst(url, ApiModelRuleConstants.ChatCompletionsPath, ApiModelRuleConstants.AnthropicMessagesPath, ApiModelRuleConstants.VersionSuffix),
			};
		}
		else if (Detected(row) == ApiModelType.OpenAI)
		{
			result = row switch
			{
				Row.ChatCompletions => url,
				Row.OllamaNative => Origin(url) + ApiModelRuleConstants.OriginChatCompletionsPath,
				Row.BareHost => Origin(url) + ApiModelRuleConstants.OriginChatCompletionsPath,
				_ => url + ApiModelRuleConstants.ChatCompletionsPath,
			};
		}
		else
		{
			// Forcing OpenAI on an Anthropic row uses the "anything else" row.
			result = url + ApiModelRuleConstants.ChatCompletionsPath;
		}

		if (!Uri.TryCreate(result, UriKind.Absolute, out var uri))
			throw new ArgumentException(ApiModelRuleConstants.UrlNotAbsoluteMessage, nameof(pastedUrl));
		return new ApiEndpoint(type, uri);
	}

	/// <summary>https, or http only for localhost, 127.0.0.1 and ::1 (FR.34.2).</summary>
	public static bool TryValidateUrl(string url, out string? error)
	{
		error = null;
		var text = (url ?? string.Empty).Trim();
		if (text.Length == 0)
		{
			error = ApiModelRuleConstants.UrlRequiredMessage;
			return false;
		}
		if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
		{
			error = ApiModelRuleConstants.UrlNotAbsoluteMessage;
			return false;
		}
		if (uri.Scheme == Uri.UriSchemeHttps)
			return true;
		if (uri.Scheme == Uri.UriSchemeHttp)
		{
			var host = uri.Host.Trim('[', ']');
			foreach (var allowed in ApiModelRuleConstants.LoopbackHosts)
				if (string.Equals(host, allowed, StringComparison.OrdinalIgnoreCase))
					return true;
		}
		error = ApiModelRuleConstants.UrlSchemeMessage;
		return false;
	}

	/// <summary>A key name for the pasted URL's host, for example openrouter.ai gives "openrouter". Always valid under the key-name rules.</summary>
	public static string SuggestKeyName(string pastedUrl)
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
			candidate = host; // an IP address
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
		if (name.Length > ApiModelRuleConstants.MaxKeyNameLength)
			name = name[..ApiModelRuleConstants.MaxKeyNameLength].TrimEnd('-', '.');
		return ApiKeyRules.IsValidName(name) ? name : fallback;
	}

	private static ApiModelType Detected(Row row)
		=> row is Row.AnthropicMessages or Row.AnthropicBase ? ApiModelType.Anthropic : ApiModelType.OpenAI;

	private static string Normalize(string pastedUrl) => (pastedUrl ?? string.Empty).Trim().TrimEnd('/');

	private static Row Classify(string url)
	{
		if (EndsWith(url, ApiModelRuleConstants.ChatCompletionsPath)) return Row.ChatCompletions;
		if (EndsWith(url, ApiModelRuleConstants.AnthropicMessagesPath)) return Row.AnthropicMessages;
		if (EndsWith(url, ApiModelRuleConstants.AnthropicBaseSuffix)) return Row.AnthropicBase;
		if (EndsWith(url, ApiModelRuleConstants.OllamaNativeChatSuffix)) return Row.OllamaNative;
		if (EndsWith(url, ApiModelRuleConstants.VersionSuffix)) return Row.V1;
		if (IsBareHost(url)) return Row.BareHost;
		return Row.Other;
	}

	private static bool EndsWith(string url, string suffix) => url.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);

	private static string Strip(string url, string suffix) => url[..^suffix.Length];

	/// <summary>Removes each suffix in turn when present, so ".../v1/chat/completions" gives the base without "/v1".</summary>
	private static string StripFirst(string url, params string[] suffixes)
	{
		foreach (var s in suffixes)
			if (EndsWith(url, s))
				url = Strip(url, s).TrimEnd('/');
		return url;
	}

	/// <summary>No path after the authority (a trailing '/' was already removed).</summary>
	private static bool IsBareHost(string url)
	{
		var i = url.IndexOf("://", StringComparison.Ordinal);
		var rest = i < 0 ? url : url[(i + 3)..];
		return rest.Length > 0 && rest.IndexOfAny(PathStarts) < 0;
	}

	/// <summary>
	/// The host of the pasted URL, lower case, without scheme, user info, port or path (FR.16.7): <c>OpenRouter.ai:443/v1</c> and
	/// <c>https://openrouter.ai</c> give <c>openrouter.ai</c>. String-based like <see cref="Origin"/>; an empty string when there is no host.
	/// </summary>
	public static string Host(string pastedUrl)
	{
		var origin = Origin(Normalize(pastedUrl));
		var i      = origin.IndexOf("://", StringComparison.Ordinal);
		var host   = i < 0 ? origin : origin[(i + 3)..];

		// Without a scheme Origin keeps the whole string: cut the path here.
		var pathStart = host.IndexOfAny(PathStarts);
		if (pathStart >= 0)
			host = host[..pathStart];

		var at = host.LastIndexOf('@');
		if (at >= 0)
			host = host[(at + 1)..];

		if (host.StartsWith('['))
		{
			// An IPv6 literal keeps its brackets; the port, if any, follows the closing one.
			var close = host.IndexOf(']');
			if (close >= 0)
				host = host[..(close + 1)];
		}
		else
		{
			var colon = host.IndexOf(':');
			if (colon >= 0)
				host = host[..colon];
		}

		return host.ToLowerInvariant();
	}

	private static string Origin(string url)
	{
		var i = url.IndexOf("://", StringComparison.Ordinal);
		if (i < 0)
			return url;
		var end = url.IndexOfAny(PathStarts, i + 3);
		return end < 0 ? url : url[..end];
	}
}
