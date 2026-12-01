namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>Token usage in Anthropic terms: input excludes cache reads/writes, output includes reasoning. No cost member: API models carry no cost accounting (FR.34.17).</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ApiModelUsage(
	int InputTokens,
	int OutputTokens,
	int CacheReadInputTokens,
	int CacheCreationInputTokens,
	int ReasoningTokens);
