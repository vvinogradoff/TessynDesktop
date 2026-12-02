using System.Text.Json.Nodes;
using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels.Translation;

public sealed partial class AnthropicToOpenAiRequestTranslator
{
	private readonly HashSet<string> _effortWords = ["low", "medium", "high", "xhigh", "max", "minimal"];

	/// <summary>
	/// thinking / output_config.effort to the reasoning object (spec 1.5). Always returns one: models that reason by default
	/// would otherwise burn max_tokens on reasoning the client never asked for.
	/// </summary>
	private JsonObject BuildReasoning(JsonObject? thinking, JsonObject? outputConfig, ApiModelTranslationOptions options)
	{
		if (!options.SupportsReasoning)
			return new JsonObject { ["enabled"] = false };

		var type = thinking?["type"].AsString();
		var effort = outputConfig?["effort"].AsString()?.ToLowerInvariant();
		var knownEffort = effort != null && _effortWords.Contains(effort) ? effort : null;

		if (type == Thinking.Disabled || (type == null && knownEffort == null))
			return new JsonObject { ["enabled"] = false };

		if (type == Thinking.Enabled && thinking?["budget_tokens"].AsInt() is { } budget and > 0)
			return options.ReasoningSupportsMaxTokens
				? new JsonObject { ["max_tokens"] = budget }
				: new JsonObject { ["effort"] = BucketEffort(budget) };

		return knownEffort != null
			? new JsonObject { ["effort"] = knownEffort }
			: new JsonObject { ["enabled"] = true };
	}

	private string BucketEffort(int budget) => budget switch
	{
		< Limits.LowEffortBudgetBelow => "low",
		< Limits.MediumEffortBudgetBelow => "medium",
		< Limits.HighEffortBudgetBelow => "high",
		_ => "max",
	};
}
