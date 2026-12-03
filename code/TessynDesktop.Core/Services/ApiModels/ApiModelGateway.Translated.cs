using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels.Translation;
using static TessynDesktop.Services.ApiModels.ApiGatewayConstants;
using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels;

public sealed partial class ApiModelGateway
{
	private readonly AnthropicToOpenAiRequestTranslator _requestTranslator = new();
	private readonly OpenAiToAnthropicResponseTranslator _responseTranslator = new();

	/// <summary>The translator options of one model (FR.34.16). The input estimate is 0, as the real captures show.</summary>
	private static ApiModelTranslationOptions OptionsOf(ApiModelDefinition model) => new(
		model.ModelName,
		EchoReasoning: model.EchoReasoning,
		EmitPings: true,
		SupportsVision: model.SupportsVision,
		SupportsReasoning: model.SupportsReasoning);

	/// <summary>Type OpenAI (FR.34.16): Anthropic Messages in, Chat Completions to the provider, Anthropic answer out.</summary>
	/// <remarks>FR.34.34: a 400 of the first attempt may be retried once, shortened (<paramref name="attempt"/>); a 400 of the retry gives the CLI the original error.</remarks>
	private async Task<ApiGatewayResult> TranslateAsync(ApiGatewayCall call, ApiContextPlan plan, IApiGatewayResponseWriter writer, string requestId,
		CancellationToken ct, RetryAttempt? attempt = null)
	{
		var options = OptionsOf(call.Model);
		TranslatedRequest translated;
		try
		{
			translated = _requestTranslator.Translate(Encoding.UTF8.GetString(BodyOf(plan, attempt)), options);
		}
		catch (ArgumentException)
		{
			return await SendAndReturnAsync(writer, new AnthropicErrorInfo(400, ErrorTypes.InvalidRequest, BadRequestMessage), requestId);
		}

		if (translated.Warnings.Count > 0)
			_log.Debug("ApiGateway: {Count} translation note(s) ({Request})", translated.Warnings.Count, requestId);

		var endpoint = ApiEndpointResolver.Resolve(call.Model.EndpointUrl, ApiModelType.OpenAI);
		using var request = new HttpRequestMessage(HttpMethod.Post, endpoint.Url)
		{
			Content = new StringContent(translated.Json, new UTF8Encoding(false), ContentTypeJson),
		};
		request.Headers.TryAddWithoutValidation(AuthorizationHeader, BearerPrefix + call.Key);
		request.Headers.Accept.ParseAdd(translated.Stream ? ContentTypeEventStream : ContentTypeJson);

		using var idle = NewIdleSource(ct);
		HttpResponseMessage response;
		try
		{
			response = await Client().SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token);
		}
		catch (Exception ex) when (IsUpstreamFailure(ex))
		{
			return await FailUpstreamAsync(call, writer, requestId, ex, ct);
		}

		RetryAttempt? next = null;
		using (response)
		{
			var status = (int)response.StatusCode;
			if (status == 401)
				return await ProviderRejectedKeyAsync(call, writer, requestId);

			try
			{
				if (!response.IsSuccessStatusCode)
				{
					var errorBody = await ReadLimitedAsync(response, idle.Token);
					if (status == 400 && attempt != null)
					{
						_guard.RetryFailed(call, status, requestId);
						return await SendAndReturnAsync(writer, _errors.Describe(status, Encoding.UTF8.GetString(attempt.OriginalBody)), requestId);
					}

					var retry = status == 400 ? _guard.PlanRetry(call, plan, _errors.MessageOf(errorBody), requestId) : null;
					if (retry == null)
					{
						var error = _errors.Describe(status, errorBody);
						return await SendAndReturnAsync(writer, error, requestId, RetryAfter(response));
					}

					next = new RetryAttempt(retry, Encoding.UTF8.GetBytes(errorBody), []);
				}
				else if (attempt != null)
					_guard.RetrySucceeded(call, plan, attempt.Retry, requestId);

				if (next == null)
					return translated.Stream
						? await StreamAsync(call, writer, requestId, response, options, idle, ct)
						: await RespondAsync(writer, requestId, response, options, idle.Token);
			}
			catch (Exception ex) when (IsUpstreamFailure(ex) && !ct.IsCancellationRequested)
			{
				return await FailUpstreamAsync(call, writer, requestId, ex, ct);
			}
		}

		// FR.34.34: the first response is closed; the shortened request goes out once.
		return await TranslateAsync(call, plan, writer, requestId, ct, next);
	}

	/// <summary>A non-streamed 2xx answer translated whole.</summary>
	private async Task<ApiGatewayResult> RespondAsync(IApiGatewayResponseWriter writer, string requestId, HttpResponseMessage response, ApiModelTranslationOptions options, CancellationToken ct)
	{
		var body = await response.Content.ReadAsStringAsync(ct);
		var translated = _responseTranslator.Translate(body, options);
		await SendJsonAsync(writer, translated.Status, translated.Body, requestId);
		return new ApiGatewayResult(translated.Status, ApiGatewayFailure.None);
	}

	/// <summary>An <c>event: error</c> the translator produced gets the request id the plain errors carry (FR.34.14).</summary>
	private static string WithRequestId(string frame, string requestId)
	{
		const string errorFrame = "event: error\ndata: ";
		if (!frame.StartsWith(errorFrame, StringComparison.Ordinal))
			return frame;

		var end = frame.IndexOf('\n', errorFrame.Length);
		var json = end < 0 ? frame[errorFrame.Length..] : frame[errorFrame.Length..end];
		if (System.Text.Json.Nodes.JsonNode.Parse(json) is not System.Text.Json.Nodes.JsonObject root || root.ContainsKey("request_id"))
			return frame;

		root["request_id"] = requestId;
		return errorFrame + root.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n\n";
	}

	/// <summary>A streamed 2xx answer: every upstream chunk is fed to the translator and every event it yields is flushed at once.</summary>
	private async Task<ApiGatewayResult> StreamAsync(ApiGatewayCall call, IApiGatewayResponseWriter writer, string requestId, HttpResponseMessage response,
		ApiModelTranslationOptions options, CancellationTokenSource idle, CancellationToken ct)
	{
		var translator = new OpenAiToAnthropicStreamTranslator(options);
		await writer.StartAsync(200,
			[new("Content-Type", ContentTypeEventStream), new("Cache-Control", CacheControlNoCache), new(RequestIdHeader, requestId)], null, ct);

		async Task WriteEventsAsync(System.Collections.Generic.IReadOnlyList<string> events)
		{
			foreach (var frame in events)
				await writer.WriteAsync(Encoding.UTF8.GetBytes(WithRequestId(frame, requestId)), ct);
		}

		await using var stream = await response.Content.ReadAsStreamAsync(idle.Token);
		await CopyBodyAsync(stream, idle, chunk => WriteEventsAsync(translator.Feed(chunk.Span)), () => translator.IsFinished);
		await WriteEventsAsync(translator.Complete());
		return new ApiGatewayResult(200, ApiGatewayFailure.None);
	}
}
