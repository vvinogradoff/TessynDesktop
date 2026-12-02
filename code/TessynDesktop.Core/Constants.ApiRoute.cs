namespace TessynDesktop;

/// <remarks>Created by Claude</remarks>
public static partial class Constants
{
	/// <summary>The environment the CLI gets for an API model turn (FR.34.11).</summary>
	public static class ApiRoute
	{
		/// <summary>Inherited variables with these prefixes are removed from every CLI environment unless the launcher sets them itself.</summary>
		public static readonly string[] StrippedPrefixes = ["ANTHROPIC_", "CLAUDE_CODE_"];

		public const string BaseUrlVariable = "ANTHROPIC_BASE_URL";
		public const string AuthTokenVariable = "ANTHROPIC_AUTH_TOKEN";
		public const string ApiKeyVariable = "ANTHROPIC_API_KEY";
		public const string SmallFastModelVariable = "ANTHROPIC_SMALL_FAST_MODEL";

		/// <summary>Every variable that names the model a background call, WebFetch or a subagent asks for.</summary>
		public static readonly string[] ModelVariables =
		[
			"ANTHROPIC_SMALL_FAST_MODEL",
			"ANTHROPIC_DEFAULT_HAIKU_MODEL",
			"ANTHROPIC_DEFAULT_SONNET_MODEL",
			"ANTHROPIC_DEFAULT_OPUS_MODEL",
			"CLAUDE_CODE_SUBAGENT_MODEL",
		];

		public const string DisableNonessentialTrafficVariable = "CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC";
		public const string AutoCompactWindowVariable = "CLAUDE_CODE_AUTO_COMPACT_WINDOW";
		public const string MaxOutputTokensVariable = "CLAUDE_CODE_MAX_OUTPUT_TOKENS";
		public const string ConfigDirVariable = "CLAUDE_CONFIG_DIR";
		public const string NoProxyVariable = "NO_PROXY";

		/// <summary>The loopback hosts the CLI must reach without a proxy (the gateway).</summary>
		public const string NoProxyValue = "127.0.0.1,localhost";

		/// <summary>The gateway URL of a model: <c>http://127.0.0.1:{port}/api-models/{id}</c>. The id is not escaped.</summary>
		public const string GatewayBaseUrlFormat = "http://127.0.0.1:{0}" + ApiModels.GatewayPathPrefix + "{1}";
	}
}
