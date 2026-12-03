using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>Upstream HTTP status + body (or an error chunk inside a 200) to an Anthropic error (spec 3).</summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class UpstreamErrorTranslator
{
	private readonly JsonSerializerOptions _jsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

	[GeneratedRegex(@"^(?<id>.+?)\s+is not a valid model ID", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
	private static partial Regex InvalidModelRegex();

	[GeneratedRegex(@"context (length|window)|too many tokens|maximum.*tokens|prompt is too long", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
	private static partial Regex ContextOverflowRegex();

	[GeneratedRegex(@"maximum[^\d]*(?<limit>\d[\d,]*)", RegexOptions.IgnoreCase)]
	private static partial Regex LimitRegex();

	[GeneratedRegex(@"(?<n>\d[\d,]*)\s+tokens", RegexOptions.IgnoreCase)]
	private static partial Regex TokensRegex();

	/// <summary>Translates a non-2xx upstream answer.</summary>
	public TranslatedResponse Translate(int upstreamStatus, string? body, string? requestId = null)
	{
		var info = Describe(upstreamStatus, body);
		return Build(info, requestId);
	}

	/// <summary>The upstream could not be reached at all (502) or timed out (504).</summary>
	public TranslatedResponse TranslateNetworkFailure(bool timedOut, string? message = null, string? requestId = null)
	{
		var info = timedOut
			? new AnthropicErrorInfo(504, ErrorTypes.Timeout, message ?? "upstream request timed out")
			: new AnthropicErrorInfo(502, ErrorTypes.Api, message ?? "upstream request failed");
		return Build(info, requestId);
	}

	/// <summary>Classifies a status/body pair.</summary>
	public AnthropicErrorInfo Describe(int upstreamStatus, string? body)
	{
		var error = ParseBody(body)?["error"];
		var message = ExtractMessage(error, body, upstreamStatus);
		return Classify(upstreamStatus, message);
	}

	/// <summary>The provider's own error message of an error body, before any rewrite (FR.34.34 classifies it); empty when there is none.</summary>
	public string MessageOf(string? body) => ExtractMessage(ParseBody(body)?["error"], body, 0);

	/// <summary>Classifies an error object found inside an HTTP 200 body or a stream chunk; the status comes from error.code.</summary>
	public AnthropicErrorInfo DescribeInline(JsonNode? error)
	{
		var message = ExtractMessage(error, null, 0);
		var status = StatusFromCode(error.AsObj()?["code"]);
		return Classify(status, message);
	}

	/// <summary>The Anthropic error JSON; the stream event is the same JSON without request_id.</summary>
	public string BuildJson(AnthropicErrorInfo info, string? requestId = null)
	{
		var root = new JsonObject
		{
			["type"] = EventTypes.Error,
			["error"] = new JsonObject { ["type"] = info.Type, ["message"] = info.Message },
		};
		if (requestId != null)
			root["request_id"] = requestId;
		return root.ToJsonString(_jsonOptions);
	}

	/// <summary>The status table of spec 3, with the context-overflow and unknown-model rewrites.</summary>
	public AnthropicErrorInfo Classify(int status, string message)
	{
		if (string.IsNullOrWhiteSpace(message))
			message = status switch
			{
				402 => Text.InsufficientCreditsMessage,
				> 0 => $"upstream returned HTTP {status}",
				_ => Text.UnparsableUpstreamMessage,
			};

		if (status == 400)
		{
			var model = InvalidModelRegex().Match(message);
			if (model.Success)
				return new AnthropicErrorInfo(404, ErrorTypes.NotFound, Truncate($"model: {model.Groups["id"].Value}"));
			if (ContextOverflowRegex().IsMatch(message))
				return new AnthropicErrorInfo(400, ErrorTypes.InvalidRequest, Truncate(RewriteContextOverflow(message)));
			return new AnthropicErrorInfo(400, ErrorTypes.InvalidRequest, Truncate(message));
		}

		return status switch
		{
			401 => new AnthropicErrorInfo(401, ErrorTypes.Authentication, Text.ProviderKeyRejectedMessage),
			402 => new AnthropicErrorInfo(402, ErrorTypes.Billing, Truncate(message)),
			403 => new AnthropicErrorInfo(403, ErrorTypes.Permission, Truncate(message)),
			404 => new AnthropicErrorInfo(404, ErrorTypes.NotFound, Truncate(message)),
			408 => new AnthropicErrorInfo(408, ErrorTypes.Timeout, Truncate(message)),
			413 => new AnthropicErrorInfo(413, ErrorTypes.RequestTooLarge, Truncate(message)),
			429 => new AnthropicErrorInfo(429, ErrorTypes.RateLimit, Truncate(message)),
			500 => new AnthropicErrorInfo(500, ErrorTypes.Api, Truncate(message)),
			502 => new AnthropicErrorInfo(502, ErrorTypes.Api, Truncate(message)),
			503 => new AnthropicErrorInfo(Limits.StatusOverloaded, ErrorTypes.Overloaded, Truncate(message)),
			>= 400 and < 500 => new AnthropicErrorInfo(status, ErrorTypes.InvalidRequest, Truncate(message)),
			_ => new AnthropicErrorInfo(status is >= 500 and < 600 ? status : 502, ErrorTypes.Api, Truncate(message)),
		};
	}

	private TranslatedResponse Build(AnthropicErrorInfo info, string? requestId) =>
		new(info.Status, BuildJson(info, requestId ?? Text.RequestIdPrefix + Guid.NewGuid().ToString("N")), null, null, []);

	private static JsonObject? ParseBody(string? body)
	{
		if (string.IsNullOrWhiteSpace(body))
			return null;
		try
		{
			return JsonNode.Parse(body.TrimStart()) as JsonObject;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static string ExtractMessage(JsonNode? error, string? body, int status)
	{
		string? message = error.AsString();
		var obj = error.AsObj();
		if (obj != null)
		{
			message = obj["message"].AsString();
			if (message == Text.ProviderReturnedError)
				message = ProviderMessage(obj) ?? message;
		}

		if (!string.IsNullOrWhiteSpace(message))
			return message;
		if (!string.IsNullOrWhiteSpace(body) && body.TrimStart().FirstOrDefault() != '{')
			return body.Trim();
		return string.Empty;
	}

	/// <summary>OpenRouter wraps a provider's 400 as "Provider returned error"; the useful text is in metadata.raw.</summary>
	private static string? ProviderMessage(JsonObject error)
	{
		var metadata = error["metadata"].AsObj();
		var raw = metadata?["raw"].AsString();
		if (raw == null)
			return null;

		string? inner = null;
		try
		{
			var node = JsonNode.Parse(raw);
			inner = node?["error"]?["message"].AsString() ?? node?["message"].AsString();
		}
		catch (JsonException)
		{
			inner = raw;
		}

		if (string.IsNullOrWhiteSpace(inner))
			return null;
		var provider = metadata?["provider_name"].AsString();
		return provider == null ? inner : $"{inner} (provider: {provider})";
	}

	private static string RewriteContextOverflow(string message)
	{
		var limit = LimitRegex().Match(message);
		var counts = TokensRegex().Matches(message).Select(m => ParseCount(m.Groups["n"].Value)).ToList();
		if (!limit.Success || counts.Count < 2)
			return message.StartsWith("prompt is too long", StringComparison.OrdinalIgnoreCase) ? message : "prompt is too long: " + message;

		var max = ParseCount(limit.Groups["limit"].Value);
		var used = counts.FirstOrDefault(c => c != max, counts[^1]);
		return $"prompt is too long: {used} tokens > {max} maximum";
	}

	private static long ParseCount(string digits) =>
		long.Parse(digits.Replace(",", ""), CultureInfo.InvariantCulture);

	private static int StatusFromCode(JsonNode? code)
	{
		var number = code.AsInt();
		if (number is >= 400 and < 600)
			return number.Value;

		var text = code.AsString();
		if (text != null && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed is >= 400 and < 600)
			return parsed;

		return text?.ToLowerInvariant() switch
		{
			"invalid_request_error" or "invalid_request" or "bad_request" => 400,
			"authentication_error" or "invalid_api_key" => 401,
			"insufficient_quota" or "insufficient_credits" => 402,
			"permission_error" => 403,
			"not_found" or "model_not_found" => 404,
			"rate_limit_exceeded" or "rate_limit_error" => 429,
			"overloaded" or "service_unavailable" => 503,
			_ => 500,
		};
	}

	private static string Truncate(string message) =>
		message.Length <= Limits.MaxErrorMessageChars ? message : message[..Limits.MaxErrorMessageChars];
}
