using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>Local /v1/messages/count_tokens estimate (spec 4): translated request bytes / 3, plus fixed tool and image costs.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AnthropicTokenEstimator
{
	private const string EstimateModel = "estimate";

	private readonly AnthropicToOpenAiRequestTranslator _translator = new();

	/// <summary>Estimated input tokens for an Anthropic request body.</summary>
	/// <param name="calibrationRatio">Running ratio last_real_prompt_tokens / last_estimate the gateway keeps per model (1 = none).</param>
	/// <exception cref="ArgumentException">The input is not a JSON object.</exception>
	public int Estimate(string anthropicJson, double calibrationRatio = 1.0)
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

		var translated = _translator.TranslateNode(source, new ApiModelTranslationOptions(EstimateModel), []);
		var extraTokens = StripBinaryParts(translated);
		if (translated["tools"] is JsonArray { Count: > 0 })
			extraTokens += Limits.ToolsOverheadTokens;

		var bytes = Encoding.UTF8.GetByteCount(translated.ToJsonString());
		var tokens = (Math.Ceiling(bytes / Limits.BytesPerToken) + extraTokens) * (calibrationRatio > 0 ? calibrationRatio : 1.0);
		return (int)Math.Ceiling(tokens);
	}

	/// <summary>The count_tokens response body.</summary>
	public string BuildResponseJson(int inputTokens) => new JsonObject { ["input_tokens"] = inputTokens }.ToJsonString();

	/// <summary>Replaces image and file payloads (base64 would dwarf the text) and returns their fixed token cost.</summary>
	private int StripBinaryParts(JsonObject translated)
	{
		var tokens = 0;
		foreach (var message in translated["messages"].AsArr()?.OfType<JsonObject>() ?? [])
		{
			if (message["content"] is not JsonArray parts)
				continue;

			foreach (var part in parts.OfType<JsonObject>())
			{
				switch (part["type"].AsString())
				{
					case BlockTypes.ImageUrl:
						tokens += Limits.ImageTokens;
						part["image_url"] = new JsonObject { ["url"] = string.Empty };
						break;
					case BlockTypes.File:
						var data = part["file"].AsObj()?["file_data"].AsString() ?? string.Empty;
						tokens += (int)Math.Ceiling(data.Length * 0.75 / Limits.BytesPerToken);
						part["file"] = new JsonObject { ["filename"] = string.Empty };
						break;
				}
			}
		}

		return tokens;
	}
}
