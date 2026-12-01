namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>Protocol literals shared by the Anthropic Messages / OpenAI Chat Completions translators.</summary>
/// <remarks>Created by Claude</remarks>
public static class ApiModelTranslationConstants
{
	public static class Roles
	{
		public const string System = "system";
		public const string User = "user";
		public const string Assistant = "assistant";
		public const string Tool = "tool";
	}

	public static class BlockTypes
	{
		public const string Text = "text";
		public const string Image = "image";
		public const string Document = "document";
		public const string ToolUse = "tool_use";
		public const string ToolResult = "tool_result";
		public const string ToolReference = "tool_reference";
		public const string Thinking = "thinking";
		public const string RedactedThinking = "redacted_thinking";
		public const string ImageUrl = "image_url";
		public const string File = "file";
		public const string Function = "function";
		public const string Message = "message";
	}

	public static class DeltaTypes
	{
		public const string Text = "text_delta";
		public const string Thinking = "thinking_delta";
		public const string InputJson = "input_json_delta";
		public const string Signature = "signature_delta";
	}

	public static class EventTypes
	{
		public const string MessageStart = "message_start";
		public const string ContentBlockStart = "content_block_start";
		public const string ContentBlockDelta = "content_block_delta";
		public const string ContentBlockStop = "content_block_stop";
		public const string MessageDelta = "message_delta";
		public const string MessageStop = "message_stop";
		public const string Ping = "ping";
		public const string Error = "error";
	}

	public static class StopReasons
	{
		public const string EndTurn = "end_turn";
		public const string ToolUse = "tool_use";
		public const string MaxTokens = "max_tokens";
		public const string Refusal = "refusal";
	}

	public static class FinishReasons
	{
		public const string Stop = "stop";
		public const string ToolCalls = "tool_calls";
		public const string Length = "length";
		public const string ContentFilter = "content_filter";
		public const string FunctionCall = "function_call";
		public const string Error = "error";
	}

	public static class ErrorTypes
	{
		public const string InvalidRequest = "invalid_request_error";
		public const string Authentication = "authentication_error";
		public const string Billing = "billing_error";
		public const string Permission = "permission_error";
		public const string NotFound = "not_found_error";
		public const string RequestTooLarge = "request_too_large";
		public const string RateLimit = "rate_limit_error";
		public const string Api = "api_error";
		public const string Timeout = "timeout_error";
		public const string Overloaded = "overloaded_error";
	}

	public static class ToolChoice
	{
		public const string Auto = "auto";
		public const string Any = "any";
		public const string Tool = "tool";
		public const string None = "none";
		public const string Required = "required";
	}

	public static class Thinking
	{
		public const string Disabled = "disabled";
		public const string Enabled = "enabled";
		public const string Adaptive = "adaptive";
	}

	public static class Text
	{
		public const string NoOutput = "(no output)";
		public const string ImageOmitted = "[image omitted: this model has no image input]";
		public const string ErrorPrefix = "Error: ";
		public const string SignaturePrefix = "tg1:";
		public const string MessageIdPrefix = "msg_";
		public const string GenerationIdPrefix = "gen-";
		public const string ToolIdPrefix = "toolu_";
		public const string RequestIdPrefix = "req_";
		public const string BillingHeaderPrefix = "x-anthropic-billing-header";
		public const string SystemSeparator = "\n\n";
		public const string ToolResultSeparator = "\n";
		public const string DefaultDocumentName = "document.pdf";
		public const string PdfMediaType = "application/pdf";
		public const string InvalidToolArgumentsKey = "__invalid_arguments";
		public const string ResponseFormatName = "response";
		public const string StreamEndedMessage = "upstream stream ended unexpectedly";
		public const string UnparsableUpstreamMessage = "upstream returned an invalid response";
		public const string ProviderKeyRejectedMessage = "API model key rejected by provider (check the key in Settings)";
		public const string InsufficientCreditsMessage = "insufficient credits";
		public const string ProviderReturnedError = "Provider returned error";
		public const string DoneMarker = "[DONE]";
	}

	public static class Limits
	{
		public const int MaxStopSequences = 4;
		public const int MaxSignatureBytes = 8192;
		public const int MaxErrorMessageChars = 500;
		public const int ImageTokens = 800;
		public const int ToolsOverheadTokens = 250;
		public const double BytesPerToken = 3.0;
		public const int LowEffortBudgetBelow = 2000;
		public const int MediumEffortBudgetBelow = 10000;
		public const int HighEffortBudgetBelow = 24000;
		public const int StatusOverloaded = 529;
	}
}
