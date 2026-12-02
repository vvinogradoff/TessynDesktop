namespace TessynDesktop;

/// <summary>
/// The constants of the API model rules (URL table, key and field limits, validation texts) that the daemon and the WPF Settings tab both apply (FR.34.2-FR.34.4, FR.34.6).
/// One source: <c>Constants.ApiModels</c> in Core aliases these members.
/// </summary>
/// <remarks>Created by Claude</remarks>
public static class ApiModelRuleConstants
{
	/// <summary>Anthropic Messages path appended to an Anthropic-type base URL (FR.34.3).</summary>
	public const string AnthropicMessagesPath = "/v1/messages";

	/// <summary>Chat Completions path (FR.34.3).</summary>
	public const string ChatCompletionsPath = "/chat/completions";

	/// <summary>Chat Completions path appended to a bare origin (FR.34.3).</summary>
	public const string OriginChatCompletionsPath = "/v1/chat/completions";

	/// <summary>Suffix of an Anthropic-compatible base URL (FR.34.3).</summary>
	public const string AnthropicBaseSuffix = "/anthropic";

	/// <summary>Suffix of Ollama's native chat API (FR.34.3).</summary>
	public const string OllamaNativeChatSuffix = "/api/chat";

	/// <summary>Version segment (FR.34.3).</summary>
	public const string VersionSuffix = "/v1";

	public const int MaxKeyValueLength = 8192;

	public const int MinKeyNameLength = 1;
	public const int MaxKeyNameLength = 64;

	public const int MinDisplayNameLength = 1;
	public const int MaxDisplayNameLength = 60;

	public const int MinContextWindow = 1_000;
	public const int MaxContextWindow = 10_000_000;
	public const int MinMaxOutputTokens = 1;
	public const int MaxMaxOutputTokens = 1_000_000;
	public const int MinTier = 0;
	public const int MaxTier = 4;

	/// <summary>Hosts for which http is allowed (FR.34.2).</summary>
	public static readonly string[] LoopbackHosts = ["localhost", "127.0.0.1", "::1"];

	public const string KeyNameInvalidMessage = "A key name is 1-64 characters: letters, digits, space, '.', '_' or '-', with no leading or trailing space.";
	public const string KeyValueInvalidMessage = "A key value is required, at most 8192 characters, with no line breaks.";
	public const string UrlRequiredMessage = "The endpoint URL is required.";
	public const string UrlNotAbsoluteMessage = "The endpoint URL must be an absolute URL.";
	public const string UrlSchemeMessage = "The endpoint URL must use https (http is allowed only for localhost, 127.0.0.1 and ::1).";
	public const string DisplayNameRequiredMessage = "The display name is required, 1-60 characters.";
	public const string DisplayNameDuplicateMessage = "Another API model already has this display name.";
	public const string ModelNameRequiredMessage = "The model name is required.";
	public const string ApiKeyNameRequiredMessage = "An API key is required.";
	public const string TierRequiredMessage = "The orchestration tier is required (0-4).";
	public const string ContextWindowRangeMessage = "The context window must be between 1,000 and 10,000,000 tokens.";
	public const string MaxOutputTokensRangeMessage = "The max output tokens must be between 1 and 1,000,000.";
}
