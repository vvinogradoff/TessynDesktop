using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>
/// Anthropic Messages request to OpenAI Chat Completions request (spec 1). Pure: no I/O, no state between calls.
/// Always dropped: metadata (user_id carries the CLI device id), cache_control, context_management, container,
/// service_tier, speed, mcp_servers, server tools, redacted_thinking, and thinking blocks unless EchoReasoning.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class AnthropicToOpenAiRequestTranslator
{
	private readonly JsonSerializerOptions _json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
	private readonly ReasoningSignatureCodec _codec = new();

	/// <summary>Translates the request JSON the claude CLI sent.</summary>
	/// <exception cref="ArgumentException">The input is not a JSON object.</exception>
	public TranslatedRequest Translate(string anthropicJson, ApiModelTranslationOptions options)
	{
		JsonObject source;
		try
		{
			source = JsonNode.Parse(anthropicJson) as JsonObject ?? throw new ArgumentException("The request must be a JSON object.", nameof(anthropicJson));
		}
		catch (JsonException ex)
		{
			throw new ArgumentException("The request is not valid JSON.", nameof(anthropicJson), ex);
		}

		var warnings = new List<string>();
		var translated = TranslateNode(source, options, warnings);
		return new TranslatedRequest(translated.ToJsonString(_json), source["stream"].AsBool() == true, warnings);
	}

	/// <summary>Same as <see cref="Translate"/> but returns the node (used by the token estimator).</summary>
	internal JsonObject TranslateNode(JsonObject source, ApiModelTranslationOptions options, List<string> warnings)
	{
		var result = new JsonObject { ["model"] = options.ProviderModel };

		var messages = new JsonArray();
		AddSystem(source["system"], messages);
		AddMessages(source["messages"].AsArr(), messages, options, warnings);
		result["messages"] = messages;

		foreach (var name in new[] { "stream", "max_tokens", "temperature", "top_p", "top_k" })
			if (source[name] is { } value)
				result[name] = value.DeepClone();

		AddStop(source["stop_sequences"].AsArr(), result);
		result["reasoning"] = BuildReasoning(source["thinking"].AsObj(), source["output_config"].AsObj(), options);
		AddResponseFormat(source, result);
		AddTools(source, result, warnings);
		return result;
	}

	private void AddStop(JsonArray? stops, JsonObject result)
	{
		if (stops == null)
			return;

		var kept = new JsonArray();
		foreach (var stop in stops.Select(s => s.AsString()).Where(s => !string.IsNullOrEmpty(s)).Take(Limits.MaxStopSequences))
			kept.Add(stop);
		if (kept.Count > 0)
			result["stop"] = kept;
	}

	/// <summary>output_config.format / output_format (json_schema) to response_format.</summary>
	private void AddResponseFormat(JsonObject source, JsonObject result)
	{
		var format = source["output_config"].AsObj()?["format"].AsObj() ?? source["output_format"].AsObj();
		var schema = format?["schema"];
		if (schema == null || format?["type"].AsString() != "json_schema")
			return;

		result["response_format"] = new JsonObject
		{
			["type"] = "json_schema",
			["json_schema"] = new JsonObject
			{
				["name"] = schema["title"].AsString() ?? Text.ResponseFormatName,
				["schema"] = schema.DeepClone(),
				["strict"] = true,
			},
		};
	}
}
