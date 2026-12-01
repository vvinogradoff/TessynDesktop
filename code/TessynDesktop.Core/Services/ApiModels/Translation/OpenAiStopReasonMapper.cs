using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>finish_reason to stop_reason (spec 2.4).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class OpenAiStopReasonMapper
{
	/// <summary>Maps a non-error finish reason; tool calls present always win over "stop".</summary>
	public string Map(string? finishReason, bool hasToolCalls)
	{
		if (hasToolCalls && finishReason is null or FinishReasons.Stop or FinishReasons.ToolCalls or FinishReasons.FunctionCall)
			return StopReasons.ToolUse;

		return finishReason switch
		{
			FinishReasons.ToolCalls or FinishReasons.FunctionCall => StopReasons.ToolUse,
			FinishReasons.Length => StopReasons.MaxTokens,
			FinishReasons.ContentFilter => StopReasons.Refusal,
			_ => StopReasons.EndTurn,
		};
	}
}
