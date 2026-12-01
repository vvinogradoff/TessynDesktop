using System;

namespace TessynDesktop;

/// <remarks>Created by Claude</remarks>
public static partial class Constants
{
	/// <summary>API models: hosted models run through the <c>claude</c> CLI and the daemon gateway (FR.34).</summary>
	public static class ApiModels
	{
		/// <summary>Prefix of every API model id (FR.34.2). Matched case-insensitively.</summary>
		public const string IdPrefix = "api:";

		/// <summary>Path prefix of the gateway on the loopback listener (FR.34.14).</summary>
		public const string GatewayPathPrefix = "/api-models/";

		/// <summary>File name of the DPAPI key store under <see cref="DataRoot"/> (FR.34.4).</summary>
		public const string KeyFileName = "api-keys.dat";

		/// <summary>Slug used when the display name has no a-z or 0-9 character (FR.34.2).</summary>
		public const string FallbackSlug = "model";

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

		/// <summary>The gateway's connect timeout to the provider (FR.34.14).</summary>
		public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);

		/// <summary>No byte from the provider for this long ends the request with 504 (FR.34.14).</summary>
		public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(300);

		public const int MaxKeyValueLength = 8192;

		public const int MinKeyNameLength = 1;
		public const int MaxKeyNameLength = 64;

		public const int MinDisplayNameLength = 1;
		public const int MaxDisplayNameLength = 60;
		public const int MaxSlugLength = 40;

		public const int MinContextWindow = 1_000;
		public const int MaxContextWindow = 10_000_000;
		public const int MinMaxOutputTokens = 1;
		public const int MaxMaxOutputTokens = 1_000_000;
		public const int MinTier = 0;
		public const int MaxTier = 4;

		/// <summary>Bytes of randomness in a gateway token (FR.34.14).</summary>
		public const int GatewayTokenBytes = 32;

		/// <summary>How many API models an unknown-id error lists before "(+N more)" (FR.34.22).</summary>
		public const int MaxListedModels = 12;

		public static readonly string[] LoopbackHosts = ["localhost", "127.0.0.1", "::1"];

		// ---- User-facing messages (FR.34.14, FR.34.22, FR.34.23, FR.34.15, FR.34.4). {0}.. are format placeholders. ----

		/// <summary>FR.34.23. {0} = model id.</summary>
		public const string MissingModelMessageFormat = "API model '{0}' no longer exists. Pick another model, or add it again in Settings > API Models.";

		/// <summary>FR.34.23, a turn. {0} = display name, {1} = key name.</summary>
		public const string MissingKeyMessageFormat = "API model '{0}': key '{1}' is not stored. Set it in Settings > API Models.";

		/// <summary>FR.34.22, a spawn/orchestrate call. {0} = display name, {1} = key name.</summary>
		public const string MissingKeyAtCallMessageFormat = "API model '{0}': key '{1}' is not stored.";

		/// <summary>FR.34.14.</summary>
		public const string ListenerDownMessage = "API models need the daemon's local listener (Settings > General > Agent tools).";

		/// <summary>FR.34.15. {0} = display name.</summary>
		public const string ProviderRejectedKeyMessageFormat = "API model '{0}': the provider rejected the key. Check it in Settings > API Models.";

		/// <summary>FR.34.22: an <c>api:</c> id not in the registry. {0} = the id, {1} = the list (see <see cref="UnknownModelListEntryFormat"/>).</summary>
		public const string UnknownModelMessageFormat = "Unknown API model '{0}'. API models: {1}";

		/// <summary>FR.34.22: the same with an empty registry. {0} = the id.</summary>
		public const string UnknownModelNoneDefinedMessageFormat = "Unknown API model '{0}'. No API models are defined; add one in Settings > API Models.";

		/// <summary>One entry of the list. {0} = id, {1} = display name.</summary>
		public const string UnknownModelListEntryFormat = "{0} ({1})";

		/// <summary>Separator between entries.</summary>
		public const string UnknownModelListSeparator = ", ";

		/// <summary>Appended after <see cref="MaxListedModels"/> entries. {0} = how many more.</summary>
		public const string UnknownModelMoreFormat = "(+{0} more)";

		/// <summary>FR.34.4: a key is refused deletion while models use it. {0} = key name, {1} = display names joined with ", ".</summary>
		public const string KeyInUseMessageFormat = "Key '{0}' is used by: {1}.";

		// ---- Validation messages. The message of an ApiModelValidationException. ----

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
		public const string UnknownIdMessage = "No API model with this id exists.";
	}
}
