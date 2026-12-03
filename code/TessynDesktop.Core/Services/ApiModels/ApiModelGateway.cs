using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using TessynDesktop.Services.ApiModels.Translation;
using static TessynDesktop.Services.ApiModels.ApiGatewayConstants;
using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels;

/// <summary>
/// The gateway handler on the daemon's loopback listener (FR.34.14): <c>POST /api-models/{id}/v1/messages[/count_tokens]</c>.
/// This part is the HTTP layer (Origin, path, token, model, key); <see cref="ProcessAsync"/> is the code path shared with the Test button.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class ApiModelGateway : IApiModelGateway
{
	private static readonly ILogger _log = Log.ForContext<ApiModelGateway>();

	private readonly IApiModelRegistry _registry;
	private readonly IApiKeyStore _keys;
	private readonly IApiGatewayTokenRegistry _tokens;
	private readonly IApiModelUpstreamClientFactory _clients;
	private readonly IAppSettingsService _settings;
	private readonly TimeSpan _idleTimeout;
	private readonly UpstreamErrorTranslator _errors = new();
	private readonly ApiContextGuard _guard;
	private readonly object _shutdownLock = new();
	private CancellationTokenSource _shutdown = new();

	public ApiModelGateway(
		IApiModelRegistry registry,
		IApiKeyStore keys,
		IApiGatewayTokenRegistry tokens,
		IApiModelUpstreamClientFactory clients,
		IAppSettingsService settings,
		TimeSpan? idleTimeout = null,
		IApiModelSessionNotices? notices = null)
	{
		_registry = registry;
		_keys = keys;
		_tokens = tokens;
		_clients = clients;
		_settings = settings;
		_idleTimeout = idleTimeout ?? Constants.ApiModels.IdleTimeout;
		_guard = new ApiContextGuard(notices);
	}

	public void CancelAll()
	{
		CancellationTokenSource old;
		lock (_shutdownLock)
		{
			old = _shutdown;
			_shutdown = new CancellationTokenSource();
		}

		try { old.Cancel(); }
		finally { old.Dispose(); }
	}

	private CancellationToken ShutdownToken
	{
		get { lock (_shutdownLock) return _shutdown.Token; }
	}

	public async Task HandleAsync(HttpListenerContext context)
	{
		var writer = new HttpListenerGatewayWriter(context.Response);
		var requestId = NewRequestId();
		try
		{
			await HandleCoreAsync(context, writer, requestId);
		}
		catch (ApiGatewayClientGoneException)
		{
			// the CLI went away; nothing to answer
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "ApiGateway: unhandled error ({Request})", requestId);
			try { await SendErrorAsync(writer, new AnthropicErrorInfo(500, ErrorTypes.Api, InternalErrorMessage), requestId); }
			catch { /* best effort */ }
		}
		finally
		{
			await writer.CompleteAsync();
		}
	}

	private async Task HandleCoreAsync(HttpListenerContext context, HttpListenerGatewayWriter writer, string requestId)
	{
		var request = context.Request;
		var ct = ShutdownToken;

		// No browser, even with a valid token.
		if (!string.IsNullOrEmpty(request.Headers[OriginHeader]))
		{
			await SendErrorAsync(writer, new AnthropicErrorInfo(403, ErrorTypes.Permission, OriginRefusedMessage), requestId);
			return;
		}

		if (!TryParseRoute(request.RawUrl ?? string.Empty, out var modelId, out var operation, out var query))
		{
			await SendErrorAsync(writer, new AnthropicErrorInfo(404, ErrorTypes.NotFound, NotFoundMessage), requestId);
			return;
		}

		if (!string.Equals(request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
		{
			await SendErrorAsync(writer, new AnthropicErrorInfo(405, ErrorTypes.InvalidRequest, MethodNotAllowedMessage), requestId, allow: "POST");
			return;
		}

		var grant = _tokens.Validate(ReadToken(request));
		if (grant == null)
		{
			await SendErrorAsync(writer, new AnthropicErrorInfo(401, ErrorTypes.Authentication, MissingTokenMessage), requestId);
			return;
		}

		if (!string.Equals(grant.ModelId, modelId, StringComparison.OrdinalIgnoreCase))
		{
			await SendErrorAsync(writer, new AnthropicErrorInfo(403, ErrorTypes.Permission, WrongModelMessage), requestId);
			return;
		}

		var model = _registry.Find(modelId);
		if (model == null)
		{
			var gone = string.Format(Constants.ApiModels.MissingModelMessageFormat, modelId);
			await SendErrorAsync(writer, new AnthropicErrorInfo(404, ErrorTypes.NotFound, gone), requestId);
			return;
		}

		var key = _keys.Load(model.ApiKeyName);
		if (string.IsNullOrEmpty(key))
		{
			var missing = string.Format(Constants.ApiModels.MissingKeyMessageFormat, model.DisplayName, model.ApiKeyName);
			await SendErrorAsync(writer, new AnthropicErrorInfo(401, ErrorTypes.Authentication, missing), requestId);
			return;
		}

		byte[] body;
		try
		{
			body = await ReadBodyAsync(request, ct);
		}
		catch (InvalidDataException)
		{
			await SendErrorAsync(writer, new AnthropicErrorInfo(413, ErrorTypes.RequestTooLarge, TooLargeMessage), requestId);
			return;
		}

		var headers = new List<KeyValuePair<string, string>>();
		foreach (var name in request.Headers.AllKeys)
		{
			if (name == null)
				continue;
			foreach (var value in request.Headers.GetValues(name) ?? [])
				headers.Add(new KeyValuePair<string, string>(name, value));
		}

		await ProcessAsync(new ApiGatewayCall(model, key, operation, query, body, headers, grant.NodeId), writer, ct, requestId);
	}

	/// <summary>Splits <c>/api-models/{id}/v1/messages[/count_tokens][?query]</c>. The id may be percent-encoded.</summary>
	private static bool TryParseRoute(string rawUrl, out string modelId, out ApiGatewayOperation operation, out string query)
	{
		modelId = string.Empty;
		operation = ApiGatewayOperation.Messages;

		var queryAt = rawUrl.IndexOf('?');
		var path = queryAt >= 0 ? rawUrl[..queryAt] : rawUrl;
		query = queryAt >= 0 ? rawUrl[queryAt..] : string.Empty;

		if (!path.StartsWith(Constants.ApiModels.GatewayPathPrefix, StringComparison.OrdinalIgnoreCase))
			return false;

		var rest = path[Constants.ApiModels.GatewayPathPrefix.Length..];
		var slash = rest.IndexOf('/');
		if (slash <= 0)
			return false;

		string id;
		try { id = Uri.UnescapeDataString(rest[..slash]); }
		catch (UriFormatException) { return false; }
		if (id.Length == 0)
			return false;

		var tail = rest[slash..].TrimEnd('/');
		if (string.Equals(tail, MessagesSuffix, StringComparison.OrdinalIgnoreCase))
			operation = ApiGatewayOperation.Messages;
		else if (string.Equals(tail, CountTokensSuffix, StringComparison.OrdinalIgnoreCase))
			operation = ApiGatewayOperation.CountTokens;
		else
			return false;

		modelId = id;
		return true;
	}

	private static string? ReadToken(HttpListenerRequest request)
	{
		var authorization = request.Headers[AuthorizationHeader];
		if (!string.IsNullOrEmpty(authorization) && authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
			return authorization[BearerPrefix.Length..].Trim();
		return request.Headers[ApiKeyHeader]?.Trim();
	}

	private static async Task<byte[]> ReadBodyAsync(HttpListenerRequest request, CancellationToken ct)
	{
		if (request.ContentLength64 > MaxBodyBytes)
			throw new InvalidDataException(TooLargeMessage);

		using var buffer = new MemoryStream(request.ContentLength64 is > 0 and < int.MaxValue ? (int)request.ContentLength64 : 4096);
		var chunk = new byte[CopyBufferBytes];
		int read;
		while ((read = await request.InputStream.ReadAsync(chunk, ct)) > 0)
		{
			buffer.Write(chunk, 0, read);
			if (buffer.Length > MaxBodyBytes)
				throw new InvalidDataException(TooLargeMessage);
		}

		return buffer.ToArray();
	}

	private static string NewRequestId() => Text.RequestIdPrefix + Guid.NewGuid().ToString("N");

	/// <summary>An Anthropic-shaped error: a plain response, or <c>event: error</c> when the stream already started.</summary>
	private async Task SendErrorAsync(IApiGatewayResponseWriter writer, AnthropicErrorInfo info, string requestId, string? allow = null, string? retryAfter = null)
	{
		var json = _errors.BuildJson(info, requestId);
		if (writer.Started)
		{
			await writer.WriteAsync(Encoding.UTF8.GetBytes($"event: {EventTypes.Error}\ndata: {json}\n\n"), CancellationToken.None);
			return;
		}

		var payload = Encoding.UTF8.GetBytes(json);
		var headers = new List<KeyValuePair<string, string>>
		{
			new("Content-Type", ContentTypeJson),
			new(RequestIdHeader, requestId),
		};
		if (allow != null)
			headers.Add(new("Allow", allow));
		if (retryAfter != null)
			headers.Add(new(RetryAfterHeader, retryAfter));

		await writer.StartAsync(info.Status, headers, payload.Length, CancellationToken.None);
		await writer.WriteAsync(payload, CancellationToken.None);
		_log.Debug("ApiGateway: {Status} {Error} ({Request})", info.Status, info.Type, requestId);
	}
}
