namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>Token usage in Anthropic terms: input excludes cache reads/writes, output includes reasoning.</summary>
/// <param name="Cost">Provider-reported cost in USD credits (not an Anthropic field; for the gateway's own accounting).</param>
/// <remarks>Created by Claude</remarks>
public sealed record ApiModelUsage(
	int InputTokens,
	int OutputTokens,
	int CacheReadInputTokens,
	int CacheCreationInputTokens,
	int ReasoningTokens,
	double? Cost);
