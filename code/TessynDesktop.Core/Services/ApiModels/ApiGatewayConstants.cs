namespace TessynDesktop.Services.ApiModels;

/// <summary>Literals of the gateway and the tester that are not user-facing texts of <c>Constants.ApiModels</c> (FR.34.8, FR.34.14-FR.34.16).</summary>
/// <remarks>Created by Claude</remarks>
public static class ApiGatewayConstants
{
	public const string ContentTypeJson = "application/json";
	public const string ContentTypeEventStream = "text/event-stream";
	public const string CacheControlNoCache = "no-cache";
	public const string RequestIdHeader = "request-id";
	public const string AnthropicVersionHeader = "anthropic-version";
	public const string AnthropicVersion = "2023-06-01";
	public const string AuthorizationHeader = "Authorization";
	public const string ApiKeyHeader = "x-api-key";
	public const string OriginHeader = "Origin";
	public const string RetryAfterHeader = "Retry-After";
	public const string BearerPrefix = "Bearer ";
	public const string QueryMarker = "?";
	public const string CountTokensSuffix = "/v1/messages/count_tokens";
	public const string MessagesSuffix = "/v1/messages";
	public const long MaxBodyBytes = 256L * 1024 * 1024;
	public const int CopyBufferBytes = 16 * 1024;
	public const int MaxProviderErrorBodyBytes = 64 * 1024;

	// ---- Anthropic-shaped errors the gateway itself produces ----
	public const string MissingTokenMessage = "The gateway token is missing or not valid.";
	public const string WrongModelMessage = "This gateway token is not valid for this model.";
	public const string OriginRefusedMessage = "Browser requests are not accepted.";
	public const string NotFoundMessage = "Not found.";
	public const string MethodNotAllowedMessage = "Method not allowed.";
	public const string BadRequestMessage = "The request body is not valid.";
	public const string TooLargeMessage = "The request body is too large.";
	public const string NetworkFailureMessageFormat = "API model '{0}': could not reach the provider ({1}).";
	public const string FailureNetwork = "connection failed";
	public const string FailureTls = "TLS failure";
	public const string FailureTimeout = "timed out";
	public const string InternalErrorMessage = "The gateway failed.";
	public const string StreamBrokenMessage = "The provider connection broke during the answer.";

	// ---- Test button (FR.34.8) ----
	public const string TestUserPrompt = "Reply with the single word OK.";
	public const string TestToolPrompt = "What is the current time in UTC? Use the get_current_time tool to find out.";
	public const string TestToolName = "get_current_time";
	public const string TestToolDescription = "Returns the current time in UTC.";
	public const string TestProbeModelPlaceholder = "test";
	public const int TestFirstMaxTokens = 1;
	public const int TestProbeMaxTokens = 512;
	public const string TestCallsTools = "The model answered and called the test tool.";
	public const string TestNoToolCall = "The model answered but did not call the test tool.";
	public const string TestKeyRejected = "The provider rejected the key.";
	public const string TestModelUnknown = "The provider does not know this model.";
	public const string TestReachableFormat = "The model answered, but the tool probe failed: {0}";
	public const string TestUnreachableFormat = "The provider could not be reached: {0}";
	public const string TestProviderErrorFormat = "the provider answered HTTP {0}";
	public const string TestMissingKeyFormat = "Key '{0}' is not stored. Save the new key first.";
	public const string NotValidModelWording = "not a valid model";
}
