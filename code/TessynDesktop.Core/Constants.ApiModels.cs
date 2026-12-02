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
		public const string AnthropicMessagesPath = ApiModelRuleConstants.AnthropicMessagesPath;

		/// <summary>Chat Completions path (FR.34.3).</summary>
		public const string ChatCompletionsPath = ApiModelRuleConstants.ChatCompletionsPath;

		/// <summary>Chat Completions path appended to a bare origin (FR.34.3).</summary>
		public const string OriginChatCompletionsPath = ApiModelRuleConstants.OriginChatCompletionsPath;

		/// <summary>Suffix of an Anthropic-compatible base URL (FR.34.3).</summary>
		public const string AnthropicBaseSuffix = ApiModelRuleConstants.AnthropicBaseSuffix;

		/// <summary>Suffix of Ollama's native chat API (FR.34.3).</summary>
		public const string OllamaNativeChatSuffix = ApiModelRuleConstants.OllamaNativeChatSuffix;

		/// <summary>Version segment (FR.34.3).</summary>
		public const string VersionSuffix = ApiModelRuleConstants.VersionSuffix;

		/// <summary>The gateway's connect timeout to the provider (FR.34.14).</summary>
		public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);

		/// <summary>No byte from the provider for this long ends the request with 504 (FR.34.14).</summary>
		public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(300);

		public const int MaxKeyValueLength = ApiModelRuleConstants.MaxKeyValueLength;

		public const int MinKeyNameLength = ApiModelRuleConstants.MinKeyNameLength;
		public const int MaxKeyNameLength = ApiModelRuleConstants.MaxKeyNameLength;

		public const int MinDisplayNameLength = ApiModelRuleConstants.MinDisplayNameLength;
		public const int MaxDisplayNameLength = ApiModelRuleConstants.MaxDisplayNameLength;
		public const int MaxSlugLength = 40;

		public const int MinContextWindow = ApiModelRuleConstants.MinContextWindow;
		public const int MaxContextWindow = ApiModelRuleConstants.MaxContextWindow;
		public const int MinMaxOutputTokens = ApiModelRuleConstants.MinMaxOutputTokens;
		public const int MaxMaxOutputTokens = ApiModelRuleConstants.MaxMaxOutputTokens;
		public const int MinTier = ApiModelRuleConstants.MinTier;
		public const int MaxTier = ApiModelRuleConstants.MaxTier;

		/// <summary>Bytes of randomness in a gateway token (FR.34.14).</summary>
		public const int GatewayTokenBytes = 32;

		/// <summary>How many API models an unknown-id error lists before "(+N more)" (FR.34.22).</summary>
		public const int MaxListedModels = 12;

		public static readonly string[] LoopbackHosts = ApiModelRuleConstants.LoopbackHosts;

		/// <summary>Provider usage tracking in the status-bar plan bars (FR.34.28-FR.34.33).</summary>
		public static class Usage
		{
			/// <summary>Provider id answered as the <c>engine</c> of usage.get when a <c>modelId</c> is asked (FR.34.33).</summary>
			public const string Engine = Constants.SessionEngines.Api;

			/// <summary>The id of Venice, the subscription-credit provider (FR.34.28). Never a session engine; shown nowhere.</summary>
			public const string Venice = "venice";

			/// <summary>The id of OpenRouter, the multi-model marketplace (FR.34.28). Never a session engine; shown nowhere.</summary>
			public const string OpenRouter = "openrouter";

			/// <summary>The well-known providers, in matching order (FR.34.28): the first whose host matches a model's endpoint is its provider.</summary>
			public static readonly ProviderUsageProvider[] Providers =
			[
				new(Venice, "api.venice.ai", Subdomain: false),
				new(OpenRouter, "openrouter.ai", Subdomain: true),
			];

			/// <summary>Fetch cadence of a tracking session (FR.34.32): the same 5 minutes as the desktop usage poller.</summary>
			public static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(Constants.Usage.PollingIntervalMinutes);

			/// <summary>Upper bound of one provider fetch (FR.34.32).</summary>
			public static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(20);

			/// <summary>How long a failed provider read is not retried on its timer (the send trigger still refetches).</summary>
			public static readonly TimeSpan FailureRetry = TimeSpan.FromMinutes(1);

			/// <summary>How long a usage.get waits for a fresh provider fetch before answering "pending".</summary>
			public static readonly TimeSpan FetchWait = TimeSpan.FromSeconds(8);

			/// <summary>Window in which usage.changed notifications of one model are merged.</summary>
			public static readonly TimeSpan ChangedWindow = TimeSpan.FromMilliseconds(250);

			public const string CreditsLabel = "Credits";
			public const string UsdLabel = "USD";
			public const string TodayLabel = "Today";
			public const string MonthLabel = "Month";

			/// <summary>Venice "Credits left 12.5 · USD left $3.00"; the USD part is dropped when the balance has none.</summary>
			public const string VeniceLineFormat = "Credits left {0:0.##} · USD left {1:$0.00}";
			public const string VeniceLineCreditsOnlyFormat = "Credits left {0:0.##}";

			/// <summary>Venice "USD left $3.00" for a balance with dollars but no bundled credits (FR.34.31, A7).</summary>
			public const string VeniceLineUsdOnlyFormat = "USD left {0:$0.00}";

			/// <summary>OpenRouter "Limit left $99.58"; without a limit the line asks the User to confirm it.</summary>
			public const string LimitLeftFormat = "Limit left {0:$0.00}";
			public const string ConfirmLimitText = "Confirm your limit on OpenRouter";
		}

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

		/// <summary>FR.34.23: a mid-run option change whose correction cannot be sent because the session's API model is gone. {0} = toggle, {1} = its new state, {2} = the reason.</summary>
		public const string MidRunCorrectionSkippedFormat = "[{0} was {1}; the correction for this run was not sent: {2}]";

		/// <summary>FR.34.4: a key is refused deletion while models use it. {0} = key name, {1} = display names joined with ", ".</summary>
		public const string KeyInUseMessageFormat = "Key '{0}' is used by: {1}.";

		// ---- Validation messages. The message of an ApiModelValidationException. ----

		public const string KeyNameInvalidMessage = ApiModelRuleConstants.KeyNameInvalidMessage;
		public const string KeyValueInvalidMessage = ApiModelRuleConstants.KeyValueInvalidMessage;
		public const string UrlRequiredMessage = ApiModelRuleConstants.UrlRequiredMessage;
		public const string UrlNotAbsoluteMessage = ApiModelRuleConstants.UrlNotAbsoluteMessage;
		public const string UrlSchemeMessage = ApiModelRuleConstants.UrlSchemeMessage;
		public const string DisplayNameRequiredMessage = ApiModelRuleConstants.DisplayNameRequiredMessage;
		public const string DisplayNameDuplicateMessage = ApiModelRuleConstants.DisplayNameDuplicateMessage;
		public const string ModelNameRequiredMessage = ApiModelRuleConstants.ModelNameRequiredMessage;
		public const string ApiKeyNameRequiredMessage = ApiModelRuleConstants.ApiKeyNameRequiredMessage;
		public const string TierRequiredMessage = ApiModelRuleConstants.TierRequiredMessage;
		public const string ContextWindowRangeMessage = ApiModelRuleConstants.ContextWindowRangeMessage;
		public const string MaxOutputTokensRangeMessage = ApiModelRuleConstants.MaxOutputTokensRangeMessage;
		public const string UnknownIdMessage = "No API model with this id exists.";
	}
}

/// <summary>One well-known usage provider (FR.34.28): its id and how its endpoint host is recognised.</summary>
/// <param name="Id">The provider id (<see cref="Constants.ApiModels.Venice"/>, <see cref="Constants.ApiModels.OpenRouter"/>).</param>
/// <param name="Host">The endpoint host, matched case-insensitively and port-insensitively.</param>
/// <param name="Subdomain">True when a <c>*.&lt;host&gt;</c> subdomain also matches.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ProviderUsageProvider(string Id, string Host, bool Subdomain);
