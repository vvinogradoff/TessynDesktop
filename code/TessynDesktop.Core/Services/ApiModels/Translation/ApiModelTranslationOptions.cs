namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>Per-model settings that drive the translators.</summary>
/// <param name="ProviderModel">The provider-side model name; it replaces the request model and is the response fallback model.</param>
/// <param name="EchoReasoning">Carry the provider reasoning_details inside the thinking signature and send them back on the next request.</param>
/// <param name="ReasoningSupportsMaxTokens">The model accepts reasoning.max_tokens; otherwise a thinking budget is bucketed into an effort word.</param>
/// <param name="EmitPings">Streaming: turn upstream SSE comment lines into Anthropic ping events (only after message_start).</param>
/// <param name="EstimatedInputTokens">Streaming: the input token estimate reported in message_start.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ApiModelTranslationOptions(
	string ProviderModel,
	bool EchoReasoning = false,
	bool ReasoningSupportsMaxTokens = false,
	bool EmitPings = false,
	int EstimatedInputTokens = 0);
