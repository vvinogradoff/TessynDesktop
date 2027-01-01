using System.Text.Json;
using Microsoft.Extensions.Options;
using Tessyn.Web.Auth;
using Tessyn.Web.Hosting;
using Tessyn.Web.Link;
using Tessyn.Web.Models;
using Tessyn.Web.Options;

namespace Tessyn.Web.Endpoints;

/// <summary>The daemon-facing relay link: /link/stream (requests down), /link/reply and /link/events (up). The token decides whose relay a daemon reaches.</summary>
/// <remarks>Created by Claude</remarks>
public static class LinkEndpoints
{
	public static void MapLinkEndpoints(this IEndpointRouteBuilder routes)
	{
		routes.MapGet(Constants.Paths.LinkStream, StreamAsync);
		routes.MapPost(Constants.Paths.LinkReply, (Delegate)ReplyAsync);
		routes.MapPost(Constants.Paths.LinkEvents, (Delegate)EventsAsync);
	}

	private static async Task StreamAsync(
		HttpContext context,
		LinkTokenValidator tokens,
		AccountRuntimes runtimes,
		SseWriter sse,
		IHostApplicationLifetime host,
		IOptions<TessynWebOptions> options)
	{
		if (tokens.Authenticate(context.Request) is not { } account)
		{
			context.Response.StatusCode = StatusCodes.Status401Unauthorized;
			return;
		}

		var protocol = context.Request.Headers[Constants.Headers.Protocol].ToString();
		if (protocol.Length > 0 && protocol != Constants.HeaderValues.ProtocolVersion)
		{
			context.Response.StatusCode = StatusCodes.Status400BadRequest;
			return;
		}

		// Ends when the daemon goes away and when the server stops: it waits up to 30 s for running requests, and the site is down for that long.
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, host.ApplicationStopping);
		var cancellation = stop.Token;
		using var lease = runtimes.Lease(account);
		var hub = lease.Runtime.Hub;
		var link = hub.Connect(context.Request.Headers[Constants.Headers.Daemon].ToString());
		try
		{
			// A new token or a suspension between the check and the connect has not seen this link, so ask once more.
			if (tokens.Authenticate(context.Request) is null)
			{
				context.Response.StatusCode = StatusCodes.Status401Unauthorized;
				return;
			}

			await sse.OpenAsync(context);
			await sse.PumpAsync(
				link.Frames,
				async frame =>
				{
					await sse.WriteFrameAsync(context.Response, null, frame, cancellation);
					link.Written(frame);
				},
				() => sse.WritePingAsync(context.Response, cancellation),
				TimeSpan.FromSeconds(options.Value.Link.PingSeconds),
				cancellation);
		}
		catch (OperationCanceledException)
		{
			// Daemon went away, or the server stops.
		}
		catch (IOException)
		{
			// Connection dropped mid-write.
		}
		finally
		{
			hub.Disconnect(link);
		}
	}

	private static async Task<IResult> ReplyAsync(HttpContext context, LinkTokenValidator tokens, AccountRuntimes runtimes)
	{
		if (tokens.Authenticate(context.Request) is not { } account)
			return Results.Unauthorized();

		using var lease = runtimes.Lease(account);
		using var slot = await lease.Runtime.LinkBodies.EnterAsync(context.RequestAborted);
		JsonDocument document;
		try
		{
			document = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
		}
		catch (JsonException)
		{
			return Results.BadRequest();
		}

		using (document)
		{
			if (document.RootElement.ValueKind != JsonValueKind.Array)
				return Results.BadRequest();

			foreach (var response in document.RootElement.EnumerateArray())
			{
				if (response.ValueKind != JsonValueKind.Object
					|| !response.TryGetProperty("id", out var id)
					|| id.ValueKind != JsonValueKind.String)
					continue;

				RpcOutcome outcome;
				if (response.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
					outcome = new RpcOutcome(null, error.GetRawText());
				else if (response.TryGetProperty("result", out var result))
					outcome = new RpcOutcome(result.GetRawText(), null);
				else
					outcome = new RpcOutcome("null", null);

				lease.Runtime.Hub.CompleteReply(id.GetString()!, outcome);
			}
		}

		return Results.NoContent();
	}

	private static async Task<IResult> EventsAsync(HttpContext context, LinkTokenValidator tokens, AccountRuntimes runtimes, WireJson json)
	{
		if (tokens.Authenticate(context.Request) is not { } account)
			return Results.Unauthorized();

		using var lease = runtimes.Lease(account);
		var runtime = lease.Runtime;
		using var slot = await runtime.LinkBodies.EnterAsync(context.RequestAborted);
		LinkEventBatch? batch;
		try
		{
			batch = await context.Request.ReadFromJsonAsync<LinkEventBatch>(json.Options, context.RequestAborted);
		}
		catch (JsonException)
		{
			return Results.BadRequest();
		}

		foreach (var item in batch?.Events ?? [])
		{
			var method = item.Method;
			if (string.IsNullOrWhiteSpace(method)
				|| method == Constants.Notifications.LinkStatus
				|| method == Constants.Notifications.Resync)
				continue;

			runtime.Hub.Publish(method, item.Params);
			if (method == Constants.Notifications.AttentionPosted)
				runtime.Push.OnAttentionPosted(item.Params);
		}

		return Results.NoContent();
	}
}
