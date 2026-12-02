using System;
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
	private async Task<ApiGatewayResult> PassThroughAsync(ApiGatewayCall call, IApiGatewayResponseWriter writer, string requestId, CancellationToken ct)
	{
		byte[] body;
		try
		{
			body = _rewriter.Rewrite(call.Body, call.Model.ModelName);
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

		using (response)
		{
			var status = (int)response.StatusCode;
			if (status == 401)
				return await ProviderRejectedKeyAsync(call, writer, requestId);

			await writer.StartAsync(status, ResponseHeaders(response, requestId), null, ct);
			try
			{
				await using var stream = await response.Content.ReadAsStreamAsync(idle.Token);
				await CopyBodyAsync(stream, idle, chunk => writer.WriteAsync(chunk, ct));
			}
			catch (Exception ex) when (IsUpstreamFailure(ex) && !ct.IsCancellationRequested)
			{
				return await FailUpstreamAsync(call, writer, requestId, ex, ct);
			}

			return new ApiGatewayResult(status, ApiGatewayFailure.None);
		}
	}
}
