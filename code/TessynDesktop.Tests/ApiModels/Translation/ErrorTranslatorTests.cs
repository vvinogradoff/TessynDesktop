using System.Text.Json.Nodes;
using TessynDesktop.Services.ApiModels.Translation;

namespace TessynDesktop.Tests.ApiModels.Translation;

/// <summary>Upstream HTTP errors to Anthropic errors (spec 3), driven by the recorded error bodies.</summary>
[Trait("TC", "AM.57")]
public class ErrorTranslatorTests
{
	private readonly UpstreamErrorTranslator _translator = new();

	private TranslatedResponse FromFixture(string file)
	{
		var mode = file.Contains(".stream.") ? ".stream" : ".nostream";
		var name = file[..file.IndexOf(mode, StringComparison.Ordinal)];
		return _translator.Translate(TranslationFixtures.Status(name + mode), TranslationFixtures.OpenAi(file));
	}

	private static (string Type, string Message) ErrorOf(TranslatedResponse response)
	{
		var error = JsonNode.Parse(response.Body)!["error"]!;
		return ((string)error["type"]!, (string)error["message"]!);
	}

	[Theory]
	[InlineData("C9a-unknown-model.stream.response.json")]
	[InlineData("C9a-unknown-model.nostream.response.json")]
	public void UnknownModel_Is404NotFound_C9a(string file)
	{
		var response = FromFixture(file);

		Assert.Equal(404, response.Status);
		Assert.Equal(("not_found_error", "model: deepseek/does-not-exist-9999"), ErrorOf(response));
	}

	[Theory]
	[InlineData("C9b-invalid-key.stream.response.json")]
	[InlineData("C9b-invalid-key.nostream.response.json")]
	public void InvalidKey_Is401_WithAProviderKeyMessage_C9b(string file)
	{
		var response = FromFixture(file);

		Assert.Equal(401, response.Status);
		var (type, message) = ErrorOf(response);
		Assert.Equal("authentication_error", type);
		Assert.Contains("API model key rejected by provider", message);
		Assert.DoesNotContain("Missing Authentication header", message);
	}

	[Theory]
	[InlineData("C9c-malformed-messages.nostream.response.json")]
	[InlineData("C9d-invalid-json.nostream.response.json")]
	[InlineData("C5l-effort-bogus.nostream.response.json")]
	public void Bad400s_AreInvalidRequestErrors(string file)
	{
		var response = FromFixture(file);

		Assert.Equal(400, response.Status);
		var (type, message) = ErrorOf(response);
		Assert.Equal("invalid_request_error", type);
		var upstream = (string)JsonNode.Parse(TranslationFixtures.OpenAi(file))!["error"]!["message"]!;
		Assert.Equal(upstream, message);
	}

	[Fact]
	public void ProviderReturnedError_UsesTheRawProviderMessage_AndNamesTheProvider_C9e()
	{
		var response = FromFixture("C9e-bad-role.nostream.response.json");

		Assert.Equal(400, response.Status);
		var (type, message) = ErrorOf(response);
		Assert.Equal("invalid_request_error", type);
		Assert.Contains("unknown variant `wizard`", message);
		Assert.EndsWith("(provider: Doubleword)", message.TrimEnd());
		Assert.True(message.Length <= 500);
		Assert.DoesNotContain("previous_errors", response.Body);
		Assert.DoesNotContain("user_id", response.Body);
		Assert.True(response.Body.Length < 1500, "the 21 KB upstream body must not be echoed");
	}

	[Fact]
	public void Body_IsTheAnthropicErrorShape_WithARequestId()
	{
		var response = _translator.Translate(500, """{"error":{"message":"boom","code":500}}""");

		var json = JsonNode.Parse(response.Body)!;
		Assert.Equal("error", (string)json["type"]!);
		Assert.StartsWith("req_", (string)json["request_id"]!);
		Assert.Null(response.Usage);
		Assert.Equal(["type", "message"], json["error"]!.AsObject().Select(p => p.Key));
	}

	[Fact]
	public void RequestId_CanBeSuppliedByTheGateway()
	{
		var response = _translator.Translate(500, "{}", "req_fixed");

		Assert.Equal("req_fixed", (string)JsonNode.Parse(response.Body)!["request_id"]!);
	}

	[Theory]
	[InlineData(400, 400, "invalid_request_error")]
	[InlineData(401, 401, "authentication_error")]
	[InlineData(402, 402, "billing_error")]
	[InlineData(403, 403, "permission_error")]
	[InlineData(404, 404, "not_found_error")]
	[InlineData(408, 408, "timeout_error")]
	[InlineData(413, 413, "request_too_large")]
	[InlineData(418, 418, "invalid_request_error")]
	[InlineData(422, 422, "invalid_request_error")]
	[InlineData(429, 429, "rate_limit_error")]
	[InlineData(500, 500, "api_error")]
	[InlineData(502, 502, "api_error")]
	[InlineData(503, 529, "overloaded_error")]
	[InlineData(504, 504, "api_error")]
	[InlineData(599, 599, "api_error")]
	public void StatusTable(int upstream, int status, string type)
	{
		var response = _translator.Translate(upstream, """{"error":{"message":"msg","code":1}}""");

		Assert.Equal(status, response.Status);
		Assert.Equal(type, ErrorOf(response).Type);
	}

	[Fact]
	public void Status402_WithoutAMessage_SaysInsufficientCredits()
	{
		Assert.Equal("insufficient credits", ErrorOf(_translator.Translate(402, "{}")).Message);
	}

	[Theory]
	[InlineData("This model's maximum context length is 128000 tokens. However, your messages resulted in 130500 tokens.", "prompt is too long: 130500 tokens > 128000 maximum")]
	[InlineData("maximum context length is 8,192 tokens, but you requested 9,000 tokens", "prompt is too long: 9000 tokens > 8192 maximum")]
	public void ContextOverflow_IsRewrittenToTheWordingTheCliRecognises(string upstream, string expected)
	{
		var response = _translator.Translate(400, new JsonObject { ["error"] = new JsonObject { ["message"] = upstream, ["code"] = 400 } }.ToJsonString());

		Assert.Equal(400, response.Status);
		Assert.Equal(("invalid_request_error", expected), ErrorOf(response));
	}

	[Fact]
	public void ContextOverflow_WithoutNumbers_StillStartsWithTheCliWording()
	{
		var message = ErrorOf(_translator.Translate(400, """{"error":{"message":"input exceeds the context window of this model","code":400}}""")).Message;

		Assert.StartsWith("prompt is too long", message);
	}

	[Fact]
	public void LongMessages_AreTruncated()
	{
		var message = ErrorOf(_translator.Translate(500, new JsonObject { ["error"] = new JsonObject { ["message"] = new string('x', 2000) } }.ToJsonString())).Message;

		Assert.Equal(500, message.Length);
	}

	[Theory]
	[InlineData("")]
	[InlineData("<html><body>Bad gateway</body></html>")]
	[InlineData("not json at all")]
	public void NonJsonBodies_StillProduceAWellFormedError(string body)
	{
		var response = _translator.Translate(502, body);

		Assert.Equal(502, response.Status);
		Assert.False(string.IsNullOrWhiteSpace(ErrorOf(response).Message));
	}

	[Fact]
	public void NetworkFailures_Are502_AndTimeouts504()
	{
		var failure = _translator.TranslateNetworkFailure(timedOut: false);
		var timeout = _translator.TranslateNetworkFailure(timedOut: true);

		Assert.Equal((502, "api_error"), (failure.Status, ErrorOf(failure).Type));
		Assert.Equal((504, "timeout_error"), (timeout.Status, ErrorOf(timeout).Type));
	}

	[Fact]
	public void ErrorsNeverEchoSecrets()
	{
		var response = _translator.Translate(401, """{"error":{"message":"bad key sk-or-v1-abcdef","code":401}}""");

		Assert.DoesNotContain("sk-or", response.Body);
	}
}
