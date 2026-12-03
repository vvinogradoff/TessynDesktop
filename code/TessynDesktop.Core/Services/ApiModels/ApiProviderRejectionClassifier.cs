using System.Globalization;
using System.Text.RegularExpressions;

namespace TessynDesktop.Services.ApiModels;

/// <summary>
/// Puts a provider 400 into the classes of FR.34.34 from its error message (already extracted from the body, OpenRouter's
/// <c>metadata.raw</c> included). Context wins over Malformed: a message that names the length is about the length.
/// </summary>
/// <remarks>Created by Claude</remarks>
public static partial class ApiProviderRejectionClassifier
{
	[GeneratedRegex(
		@"context[ _-]?(length|window|size|limit)|too many tokens|maximum[^.\n]{0,60}tokens|prompt is too long|(input|request|prompt|message|messages|conversation)\s+(is\s+|are\s+)?too\s+(long|large)|exceed(s|ed|ing)?[^.\n]{0,60}(tokens|context|length)|token limit|reduce the length",
		RegexOptions.IgnoreCase | RegexOptions.Singleline)]
	private static partial Regex ContextRegex();

	[GeneratedRegex(
		@"tool[_ ]?(use|call|calls|result|choice)|tool_call_id|function[_ ]call|\bjson\b|schema|\brole\b|unknown (parameter|field|argument|property)|unrecognized|not supported|unsupported|\bimage\b|\bmodel\b|invalid (type|value|role|format|enum|base64|url)",
		RegexOptions.IgnoreCase | RegexOptions.Singleline)]
	private static partial Regex MalformedRegex();

	[GeneratedRegex(@"(maximum|max|limit)[^\d\n]{0,40}(?<limit>\d[\d,]{2,})", RegexOptions.IgnoreCase)]
	private static partial Regex LimitRegex();

	/// <summary>Classifies the message of a provider 400. An empty message is Unclear.</summary>
	public static ApiProviderRejection Classify(string? message)
	{
		if (string.IsNullOrWhiteSpace(message))
			return new ApiProviderRejection(ApiProviderRejectionKind.Unclear, null);

		if (ContextRegex().IsMatch(message))
			return new ApiProviderRejection(ApiProviderRejectionKind.Context, StatedLimit(message));

		return MalformedRegex().IsMatch(message)
			? new ApiProviderRejection(ApiProviderRejectionKind.Malformed, null)
			: new ApiProviderRejection(ApiProviderRejectionKind.Unclear, null);
	}

	private static int? StatedLimit(string message)
	{
		var match = LimitRegex().Match(message);
		if (!match.Success)
			return null;

		return int.TryParse(match.Groups["limit"].Value.Replace(",", string.Empty), NumberStyles.None, CultureInfo.InvariantCulture, out var limit)
			&& limit >= Constants.ApiModels.MinContextWindow && limit <= Constants.ApiModels.MaxContextWindow
				? limit
				: null;
	}
}
