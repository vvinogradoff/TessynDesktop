using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels.Translation;
using static TessynDesktop.Services.ApiModels.ApiGatewayConstants;
using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels;

public sealed partial class ApiModelGateway
{
	private readonly AnthropicBodyRewriter _rewriter = new();

	/// <summary>Type Anthropic (FR.34.15): forward the body with two edits and the CLI's headers with the stored key, stream the answer back unchanged.</summary>
	/// <remarks>FR.34.34: a 400 of the first attempt may be retried once, shortened (<paramref name="attempt"/>); a 400 of the retry gives the CLI the original error.</remarks>
	private async Task<ApiGatewayResult> PassThroughAsync(ApiGatewayCall call, ApiContextPlan plan, IApiGatewayResponseWriter writer, string requestId,
		CancellationToken ct, RetryAttempt? attempt = null)
	{
		byte[] body;
		try
		{
			body = _rewriter.Rewrite(BodyOf(plan, attempt), call.Model.ModelName);
		}
		catch (JsonException)
		{
			return await SendAndReturnAsync(writer, new AnthropicErrorInfo(400, ErrorTypes.InvalidRequest, BadRequestMessage), requestId);
		}

		var endpoint = ApiEndpointResolver.Resolve(call.Model.EndpointUrl, ApiModelType.Anthropic);
		var uri = new Uri(endpoint.Url.AbsoluteUri.TrimEnd('/') + Constants.ApiModels.AnthropicMessagesPath + call.Query);

		using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new ByteArrayContent(body) };
		string? contentType = null;
		foreach (var (name, value) in call.Headers)
		{
			if (!GatewayHeaderFilter.ForwardRequestHeader(name))
				continue;
			if (string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase))
				contentType = value;
			else
				request.Headers.TryAddWithoutValidation(name, value);
		}

		request.Content.Headers.ContentType = MediaTypeHeaderValue.TryParse(contentType, out var parsed) ? parsed : new MediaTypeHeaderValue(ContentTypeJson);
		request.Headers.TryAddWithoutValidation(AuthorizationHeader, BearerPrefix + call.Key);
		request.Headers.TryAddWithoutValidation(ApiKeyHeader, call.Key);
		if (!request.Headers.Contains(AnthropicVersionHeader))
			request.Headers.TryAddWithoutValidation(AnthropicVersionHeader, AnthropicVersion);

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
				await using var stream = await response.Content.ReadAsStreamAsync(idle.Token);
				byte[] head = [];
				if (status == 400 && (attempt != null || plan.CanRetry))
				{
					head = await ReadUpToAsync(stream, MaxProviderErrorBodyBytes, idle.Token);
					if (attempt != null)
					{
						_guard.RetryFailed(call, status, requestId);
						await writer.StartAsync(status, attempt.OriginalHeaders, attempt.OriginalBody.Length, ct);
						await writer.WriteAsync(attempt.OriginalBody, ct);
						return new ApiGatewayResult(status, ApiGatewayFailure.None);
					}

					var retry = _guard.PlanRetry(call, plan, _errors.MessageOf(System.Text.Encoding.UTF8.GetString(head)), requestId);
					if (retry != null)
						next = new RetryAttempt(retry, head, ResponseHeaders(response, requestId));
				}
				else if (attempt != null && response.IsSuccessStatusCode)
					_guard.RetrySucceeded(call, plan, attempt.Retry, requestId);

				if (next == null)
				{
					await writer.StartAsync(status, ResponseHeaders(response, requestId), null, ct);
					if (head.Length > 0)
						await writer.WriteAsync(head, ct);
					await CopyBodyAsync(stream, idle, chunk => writer.WriteAsync(chunk, ct));
				}
			}
			catch (Exception ex) when (IsUpstreamFailure(ex) && !ct.IsCancellationRequested)
			{
				return await FailUpstreamAsync(call, writer, requestId, ex, ct);
			}

			if (next == null)
				return new ApiGatewayResult(status, ApiGatewayFailure.None);
		}

		// FR.34.34: the first response is closed; the shortened request goes out once.
		return await PassThroughAsync(call, plan, writer, requestId, ct, next);
	}
}
