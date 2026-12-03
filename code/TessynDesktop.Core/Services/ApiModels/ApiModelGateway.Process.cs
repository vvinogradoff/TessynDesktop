using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Authentication;
using System.Text;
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
	private readonly AnthropicTokenEstimator _estimator = new();

	public Task<ApiGatewayResult> ProcessAsync(ApiGatewayCall call, IApiGatewayResponseWriter writer, CancellationToken cancellationToken) =>
		ProcessAsync(call, writer, cancellationToken, NewRequestId());

	private async Task<ApiGatewayResult> ProcessAsync(ApiGatewayCall call, IApiGatewayResponseWriter writer, CancellationToken callerToken, string requestId)
	{
		using var linked = CancellationTokenSource.CreateLinkedTokenSource(callerToken, ShutdownToken);
		var ct = linked.Token;
		ApiGatewayResult result;
		try
		{
			if (call.Operation == ApiGatewayOperation.CountTokens)
				result = await CountTokensAsync(call, writer, requestId);
			else
			{
				// FR.34.34, FR.34.35: the guard sees every session request before it is sent (a no-op for the Test button).
				var plan = _guard.Prepare(call, requestId);
				result = call.Model.Type == ApiModelType.Anthropic
					? await PassThroughAsync(call, plan, writer, requestId, ct)
					: await TranslateAsync(call, plan, writer, requestId, ct);
			}
		}
		catch (ApiGatewayClientGoneException)
		{
			result = new ApiGatewayResult(0, ApiGatewayFailure.ClientGone);
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
			result = new ApiGatewayResult(0, ApiGatewayFailure.Cancelled);
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "ApiGateway: failed ({Request})", requestId);
			await TrySendErrorAsync(writer, new AnthropicErrorInfo(500, ErrorTypes.Api, InternalErrorMessage), requestId);
			result = new ApiGatewayResult(500, ApiGatewayFailure.None, InternalErrorMessage);
		}

		_log.Debug("ApiGateway: model {Model} type {Type} status {Status} failure {Failure} ({Request})",
			call.Model.Id, call.Model.Type, result.Status, result.Failure, requestId);
		return result;
	}

	/// <summary>count_tokens is answered locally and never forwarded (FR.34.14).</summary>
	private async Task<ApiGatewayResult> CountTokensAsync(ApiGatewayCall call, IApiGatewayResponseWriter writer, string requestId)
	{
		int tokens;
		try
		{
			tokens = _estimator.Estimate(Encoding.UTF8.GetString(call.Body));
		}
		catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
		{
			return await SendAndReturnAsync(writer, new AnthropicErrorInfo(400, ErrorTypes.InvalidRequest, BadRequestMessage), requestId);
		}

		await SendJsonAsync(writer, 200, _estimator.BuildResponseJson(tokens), requestId);
		return new ApiGatewayResult(200, ApiGatewayFailure.None);
	}

	// ---- shared helpers ----

	/// <summary>The one shortened retry of FR.34.34 in flight, with the original 400 the CLI gets when the retry is refused too.</summary>
	/// <param name="Retry">The shortened request.</param>
	/// <param name="OriginalBody">The first error body as read (at most 64 KB).</param>
	/// <param name="OriginalHeaders">The first error's forwarded headers (pass-through only).</param>
	private sealed record RetryAttempt(ApiContextRetry Retry, byte[] OriginalBody, IReadOnlyList<KeyValuePair<string, string>> OriginalHeaders);

	/// <summary>The body an attempt sends: the shortened retry, or the plan's body.</summary>
	private static byte[] BodyOf(ApiContextPlan plan, RetryAttempt? attempt) => attempt?.Retry.Body ?? plan.Body;

	/// <summary>Reads at most <paramref name="limit"/> bytes of an error body; the rest stays in the stream.</summary>
	private static async Task<byte[]> ReadUpToAsync(Stream stream, int limit, CancellationToken ct)
	{
		using var buffer = new MemoryStream();
		var chunk = new byte[CopyBufferBytes];
		while (buffer.Length < limit)
		{
			var read = await stream.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, limit - buffer.Length)), ct);
			if (read <= 0)
				break;
			buffer.Write(chunk, 0, read);
		}

		return buffer.ToArray();
	}

	private async Task<ApiGatewayResult> SendAndReturnAsync(IApiGatewayResponseWriter writer, AnthropicErrorInfo info, string requestId, string? retryAfter = null)
	{
		await SendErrorAsync(writer, info, requestId, retryAfter: retryAfter);
		return new ApiGatewayResult(info.Status, ApiGatewayFailure.None, info.Message);
	}

	private async Task TrySendErrorAsync(IApiGatewayResponseWriter writer, AnthropicErrorInfo info, string requestId)
	{
		try { await SendErrorAsync(writer, info, requestId); }
		catch { /* the client is gone or the response is closed */ }
	}

	private static async Task SendJsonAsync(IApiGatewayResponseWriter writer, int status, string json, string requestId)
	{
		var payload = Encoding.UTF8.GetBytes(json);
		await writer.StartAsync(status,
			[new("Content-Type", ContentTypeJson), new(RequestIdHeader, requestId)], payload.Length, CancellationToken.None);
		await writer.WriteAsync(payload, CancellationToken.None);
	}

	/// <summary>The 401 of the provider becomes the stated message (FR.34.15).</summary>
	private Task<ApiGatewayResult> ProviderRejectedKeyAsync(ApiGatewayCall call, IApiGatewayResponseWriter writer, string requestId) =>
		SendAndReturnAsync(writer,
			new AnthropicErrorInfo(401, ErrorTypes.Authentication, string.Format(Constants.ApiModels.ProviderRejectedKeyMessageFormat, call.Model.DisplayName)),
			requestId);

	private HttpClient Client() => _clients.GetClient(_settings.Settings.HttpsProxy);

	/// <summary>A cancellation source that fires when the provider sends nothing for the idle timeout; call <see cref="CancellationTokenSource.CancelAfter(TimeSpan)"/> after each read.</summary>
	private CancellationTokenSource NewIdleSource(CancellationToken ct)
	{
		var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
		idle.CancelAfter(_idleTimeout);
		return idle;
	}

	/// <summary>Reads the provider body in chunks, resets the idle timer after each, and hands every chunk on at once (flushed per chunk).</summary>
	private async Task CopyBodyAsync(Stream upstream, CancellationTokenSource idle, Func<ReadOnlyMemory<byte>, Task> onChunk, Func<bool>? stop = null)
	{
		var buffer = new byte[CopyBufferBytes];
		int read;
		while ((read = await upstream.ReadAsync(buffer, idle.Token)) > 0)
		{
			idle.CancelAfter(_idleTimeout);
			await onChunk(buffer.AsMemory(0, read));
			if (stop?.Invoke() == true)
				return;
		}
	}

	private static async Task<string> ReadLimitedAsync(HttpResponseMessage response, CancellationToken ct)
	{
		await using var stream = await response.Content.ReadAsStreamAsync(ct);
		using var buffer = new MemoryStream();
		var chunk = new byte[CopyBufferBytes];
		int read;
		while ((read = await stream.ReadAsync(chunk, ct)) > 0 && buffer.Length < MaxProviderErrorBodyBytes)
			buffer.Write(chunk, 0, read);
		return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
	}

	/// <summary>Turns a network failure into an Anthropic error (or an <c>event: error</c> after the stream started). Never echoes the exception text.</summary>
	private async Task<ApiGatewayResult> FailUpstreamAsync(ApiGatewayCall call, IApiGatewayResponseWriter writer, string requestId, Exception ex, CancellationToken ct)
	{
		var (failure, kind) = Classify(ex);
		var timedOut = failure == ApiGatewayFailure.Timeout;
		var message = string.Format(NetworkFailureMessageFormat, call.Model.DisplayName, kind);
		var info = timedOut
			? new AnthropicErrorInfo(504, ErrorTypes.Timeout, message)
			: new AnthropicErrorInfo(502, ErrorTypes.Api, message);
		if (ct.IsCancellationRequested)
			throw new OperationCanceledException(ct);

		_log.Debug("ApiGateway: provider failure {Failure} ({Request})", failure, requestId);
		await SendErrorAsync(writer, info, requestId);
		return new ApiGatewayResult(info.Status, failure, kind);
	}

	private static (ApiGatewayFailure Failure, string Kind) Classify(Exception ex)
	{
		for (var inner = ex; inner != null; inner = inner.InnerException)
		{
			if (inner is AuthenticationException)
				return (ApiGatewayFailure.Tls, FailureTls);
			if (inner is TimeoutException or OperationCanceledException)
				return (ApiGatewayFailure.Timeout, FailureTimeout);
		}

		return (ApiGatewayFailure.Network, FailureNetwork);
	}

	/// <summary>True for an exception that means "the provider could not be read", not "the client left".</summary>
	private static bool IsUpstreamFailure(Exception ex) => ex is not ApiGatewayClientGoneException;

	private static List<KeyValuePair<string, string>> ResponseHeaders(HttpResponseMessage response, string requestId)
	{
		var headers = new List<KeyValuePair<string, string>>();
		foreach (var header in response.Headers)
			if (GatewayHeaderFilter.ForwardResponseHeader(header.Key))
				foreach (var value in header.Value)
					headers.Add(new(header.Key, value));
		foreach (var header in response.Content.Headers)
			if (GatewayHeaderFilter.ForwardResponseHeader(header.Key))
				foreach (var value in header.Value)
					headers.Add(new(header.Key, value));
		return headers;
	}

	private static string? RetryAfter(HttpResponseMessage response) =>
		response.Headers.TryGetValues(RetryAfterHeader, out var values) ? string.Join(",", values) : null;
}
