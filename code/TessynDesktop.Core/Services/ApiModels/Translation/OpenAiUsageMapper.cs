using System.Text.Json.Nodes;

namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>OpenAI usage to Anthropic usage (spec 2.5).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class OpenAiUsageMapper
{
	/// <summary>Maps an OpenAI usage object; a missing one yields zeros.</summary>
	public ApiModelUsage Map(JsonNode? usageNode)
	{
		var usage = usageNode.AsObj();
		if (usage == null)
			return new ApiModelUsage(0, 0, 0, 0, 0, null);

		var prompt = usage["prompt_tokens"].AsInt() ?? 0;
		var completion = usage["completion_tokens"].AsInt() ?? 0;
		var details = usage["prompt_tokens_details"].AsObj();
		var cached = details?["cached_tokens"].AsInt() ?? 0;
		var written = details?["cache_write_tokens"].AsInt() ?? 0;
		var reasoning = usage["completion_tokens_details"].AsObj()?["reasoning_tokens"].AsInt() ?? 0;

		return new ApiModelUsage(
			Math.Max(0, prompt - cached - written),
			completion,
			cached,
			written,
			reasoning,
			usage["cost"].AsDouble());
	}

	/// <summary>The Anthropic usage JSON object.</summary>
	public JsonObject ToJson(ApiModelUsage usage) => new()
	{
		["input_tokens"] = usage.InputTokens,
		["output_tokens"] = usage.OutputTokens,
		["cache_read_input_tokens"] = usage.CacheReadInputTokens,
		["cache_creation_input_tokens"] = usage.CacheCreationInputTokens,
	};
}
