using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using static TessynDesktop.Services.ApiModels.ApiGatewayConstants;

namespace TessynDesktop.Services.ApiModels;

/// <summary>
/// The Test button (FR.34.8). It sends two requests through the gateway's own code path (<see cref="IApiModelGateway.ProcessAsync"/>, not a copy):
/// one for a single token of output, then a tool-call probe. It only reports; it never changes the Type or the URL.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiModelTester : IApiModelTester
{
	private readonly IApiModelGateway _gateway;
	private readonly IApiKeyStore _keys;

	public ApiModelTester(IApiModelGateway gateway, IApiKeyStore keys)
	{
		_gateway = gateway;
		_keys = keys;
	}

	public async Task<ApiModelTestResult> TestAsync(ApiModelDefinition model, CancellationToken cancellationToken)
	{
		var clock = Stopwatch.StartNew();
		ApiModelTestResult Result(ApiModelTestOutcome outcome, string detail) => new(outcome, detail, clock.Elapsed);

		var key = _keys.Load(model.ApiKeyName);
		if (string.IsNullOrEmpty(key))
			return Result(ApiModelTestOutcome.KeyRejected, string.Format(TestMissingKeyFormat, model.ApiKeyName));

		var first = await SendAsync(model, key, FirstBody(), cancellationToken);
		var failure = Interpret(first, probe: false);
		if (failure != null)
			return Result(failure.Value.Outcome, failure.Value.Detail);

		var second = await SendAsync(model, key, ProbeBody(), cancellationToken);
		var probeFailure = Interpret(second, probe: true);
		if (probeFailure != null)
			return Result(probeFailure.Value.Outcome, probeFailure.Value.Detail);

		return HasToolCall(second.Body)
			? Result(ApiModelTestOutcome.CallsTools, TestCallsTools)
			: Result(ApiModelTestOutcome.AnswersButNoToolCall, TestNoToolCall);
	}

	private sealed record Exchange(ApiGatewayResult Result, int Status, string Body);

	private async Task<Exchange> SendAsync(ApiModelDefinition model, string key, string json, CancellationToken ct)
	{
		var writer = new BufferedGatewayWriter();
		var headers = new List<KeyValuePair<string, string>>
		{
			new("Content-Type", ContentTypeJson),
			new(AnthropicVersionHeader, AnthropicVersion),
		};
		var call = new ApiGatewayCall(model, key, ApiGatewayOperation.Messages, string.Empty, Encoding.UTF8.GetBytes(json), headers);
		var result = await _gateway.ProcessAsync(call, writer, ct);
		return new Exchange(result, writer.Status, writer.Body);
	}

	/// <summary>Null when the exchange succeeded; otherwise the outcome it maps to.</summary>
	private static (ApiModelTestOutcome Outcome, string Detail)? Interpret(Exchange exchange, bool probe)
	{
		var failure = exchange.Result.Failure;
		if (failure is ApiGatewayFailure.Network or ApiGatewayFailure.Tls or ApiGatewayFailure.Timeout)
		{
			var detail = exchange.Result.Detail ?? FailureNetwork;
			return probe
				? (ApiModelTestOutcome.Reachable, string.Format(TestReachableFormat, detail))
				: (ApiModelTestOutcome.Unreachable, string.Format(TestUnreachableFormat, detail));
		}

		if (failure is ApiGatewayFailure.Cancelled or ApiGatewayFailure.ClientGone)
			throw new OperationCanceledException();

		var status = exchange.Status;
		if (status is >= 200 and < 300)
			return null;

		if (!probe)
		{
			if (status is 401 or 403)
				return (ApiModelTestOutcome.KeyRejected, TestKeyRejected);
			if (status == 404 || (status == 400 && exchange.Body.Contains(NotValidModelWording, StringComparison.OrdinalIgnoreCase)))
				return (ApiModelTestOutcome.ModelUnknown, TestModelUnknown);
			return (ApiModelTestOutcome.Unreachable, string.Format(TestUnreachableFormat, string.Format(TestProviderErrorFormat, status)));
		}

		return (ApiModelTestOutcome.Reachable, string.Format(TestReachableFormat, string.Format(TestProviderErrorFormat, status)));
	}

	private static bool HasToolCall(string body)
	{
		try
		{
			return JsonNode.Parse(body)?["content"] is JsonArray content
			       && content.OfType<JsonObject>().Any(block => block["type"]?.GetValue<string>() == "tool_use");
		}
		catch (JsonException)
		{
			return false;
		}
	}

	private static string FirstBody() => new JsonObject
	{
		["model"] = TestProbeModelPlaceholder,
		["max_tokens"] = TestFirstMaxTokens,
		["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = TestUserPrompt }),
	}.ToJsonString();

	private static string ProbeBody() => new JsonObject
	{
		["model"] = TestProbeModelPlaceholder,
		["max_tokens"] = TestProbeMaxTokens,
		["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = TestToolPrompt }),
		["tools"] = new JsonArray(new JsonObject
		{
			["name"] = TestToolName,
			["description"] = TestToolDescription,
			["input_schema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject(), ["additionalProperties"] = false },
		}),
	}.ToJsonString();
}
