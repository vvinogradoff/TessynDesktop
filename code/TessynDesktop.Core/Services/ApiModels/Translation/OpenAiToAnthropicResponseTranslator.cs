using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>OpenAI Chat Completions response body to an Anthropic message (spec 2.1, 2.2, 2.4, 2.5). Pure.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class OpenAiToAnthropicResponseTranslator
{
	private readonly JsonSerializerOptions _json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
	private readonly OpenAiUsageMapper _usage = new();
	private readonly OpenAiStopReasonMapper _stopReasons = new();
	private readonly ReasoningSignatureCodec _codec = new();
	private readonly UpstreamErrorTranslator _errors = new();

	/// <summary>Translates a 2xx body. Leading whitespace is tolerated; an error object inside the 200 becomes an Anthropic error.</summary>
	public TranslatedResponse Translate(string body, ApiModelTranslationOptions options)
	{
		var root = Parse(body);
		if (root == null)
			return _errors.Translate(502, null);

		var choice = root["choices"].AsArr()?.FirstOrDefault().AsObj();
		var inlineError = root["error"] ?? choice?["error"];
		if (inlineError != null || choice == null || choice["finish_reason"].AsString() == FinishReasons.Error)
			return InlineError(inlineError);

		var warnings = new List<string>();
		var message = choice["message"].AsObj() ?? new JsonObject();
		var content = BuildContent(message, options, out var hasToolCalls, out var refused);
		var usage = _usage.Map(root["usage"]);
		var stopReason = refused ? StopReasons.Refusal : _stopReasons.Map(choice["finish_reason"].AsString(), hasToolCalls);

		if (stopReason == StopReasons.MaxTokens && usage.ReasoningTokens > 0 && usage.ReasoningTokens >= usage.OutputTokens)
			warnings.Add("reasoning consumed the whole max_tokens budget");

		var result = new JsonObject
		{
			["id"] = MessageId(root["id"].AsString()),
			["type"] = BlockTypes.Message,
			["role"] = Roles.Assistant,
			["model"] = root["model"].AsString() ?? options.ProviderModel,
			["content"] = content,
			["stop_reason"] = stopReason,
			["stop_sequence"] = null,
			["usage"] = _usage.ToJson(usage),
		};
		return new TranslatedResponse(200, result.ToJsonString(_json), usage, stopReason, warnings);
	}

	private TranslatedResponse InlineError(JsonNode? error)
	{
		var info = error == null
			? new AnthropicErrorInfo(502, ErrorTypes.Api, Text.UnparsableUpstreamMessage)
			: _errors.DescribeInline(error);
		return new TranslatedResponse(info.Status, _errors.BuildJson(info, Text.RequestIdPrefix + Guid.NewGuid().ToString("N")), null, null, []);
	}

	private JsonObject? Parse(string body)
	{
		try
		{
			return JsonNode.Parse(body.TrimStart('﻿', ' ', '\t', '\r', '\n')) as JsonObject;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	/// <summary>msg_ plus the generation id without its "gen-" prefix.</summary>
	public string MessageId(string? upstreamId)
	{
		if (string.IsNullOrEmpty(upstreamId))
			return Text.MessageIdPrefix + Guid.NewGuid().ToString("N");

		return Text.MessageIdPrefix + (upstreamId.StartsWith(Text.GenerationIdPrefix, StringComparison.Ordinal)
			? upstreamId[Text.GenerationIdPrefix.Length..]
			: upstreamId);
	}

	/// <summary>thinking (reasoning), text, then one tool_use per call, in that order.</summary>
	private JsonArray BuildContent(JsonObject message, ApiModelTranslationOptions options, out bool hasToolCalls, out bool refused)
	{
		var content = new JsonArray();
		var reasoning = ReasoningText(message);
		if (reasoning.Length > 0)
			content.Add(new JsonObject
			{
				["type"] = BlockTypes.Thinking,
				["thinking"] = reasoning,
				["signature"] = options.EchoReasoning ? _codec.Encode(message["reasoning_details"].AsArr()) : string.Empty,
			});

		var text = ContentText(message["content"]);
		var refusal = message["refusal"].AsString();
		refused = string.IsNullOrEmpty(text) && !string.IsNullOrEmpty(refusal);
		if (refused)
			text = refusal!;
		if (!string.IsNullOrEmpty(text))
			content.Add(new JsonObject { ["type"] = BlockTypes.Text, ["text"] = text });

		var calls = message["tool_calls"].AsArr()?.OfType<JsonObject>().ToList() ?? [];
		hasToolCalls = calls.Count > 0;
		foreach (var call in calls)
			content.Add(ToolUse(call));
		return content;
	}

	private string ReasoningText(JsonObject message)
	{
		if (message["reasoning"].AsString() is { Length: > 0 } reasoning)
			return reasoning;
		if (message["reasoning_content"].AsString() is { Length: > 0 } reasoningContent)
			return reasoningContent;

		var details = new StringBuilder();
		foreach (var detail in message["reasoning_details"].AsArr()?.OfType<JsonObject>() ?? [])
			details.Append(detail["text"].AsString());
		return details.ToString();
	}

	/// <summary>The message text; a parts array is concatenated, null and "" both mean none.</summary>
	private string ContentText(JsonNode? content)
	{
		if (content.AsString() is { } text)
			return text;
		if (content is not JsonArray parts)
			return string.Empty;

		return string.Concat(parts.OfType<JsonObject>().Select(p => p["text"].AsString()));
	}

	private JsonObject ToolUse(JsonObject call)
	{
		var function = call["function"].AsObj();
		var id = call["id"].AsString();
		return new JsonObject
		{
			["type"] = BlockTypes.ToolUse,
			["id"] = string.IsNullOrEmpty(id) ? Text.ToolIdPrefix + Guid.NewGuid().ToString("N") : id,
			["name"] = function?["name"].AsString() ?? string.Empty,
			["input"] = ParseArguments(function?["arguments"].AsString()),
		};
	}

	/// <summary>
	/// Arguments are a JSON string. Empty means no input; an unparsable string is surfaced under a key the tool
	/// will reject, so the model sees the failure and retries.
	/// </summary>
	public JsonObject ParseArguments(string? arguments)
	{
		if (string.IsNullOrWhiteSpace(arguments))
			return new JsonObject();

		try
		{
			if (JsonNode.Parse(arguments) is JsonObject parsed)
				return parsed;
		}
		catch (JsonException)
		{
		}

		return new JsonObject { [Text.InvalidToolArgumentsKey] = arguments };
	}
}
