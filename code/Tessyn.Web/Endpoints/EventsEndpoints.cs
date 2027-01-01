using Microsoft.Extensions.Options;
using Tessyn.Web.Auth;
using Tessyn.Web.Hosting;
using Tessyn.Web.Link;
using Tessyn.Web.Options;

namespace Tessyn.Web.Endpoints;

/// <summary>GET /api/events: SSE stream of daemon notifications with Last-Event-ID resume.</summary>
/// <remarks>Created by Claude</remarks>
public static class EventsEndpoints
{
	public static void MapEventsEndpoints(this IEndpointRouteBuilder routes)
	{
		routes.MapGet(Constants.Paths.Events, StreamAsync).RequireAuthorization();
	}

	private static async Task StreamAsync(
		HttpContext context,
		AccountRuntimes runtimes,
		AuthSessionService sessions,
		SseWriter sse,
		TimeProvider time,
		IHostApplicationLifetime host,
		IOptions<TessynWebOptions> options)
	{
		long? lastEventId = long.TryParse(context.Request.Headers[Constants.Headers.LastEventId].ToString(), out var parsed) ? parsed : null;
		using var lease = runtimes.Lease(context.User);
		var hub = lease.Runtime.Hub;
		var subscription = hub.Subscribe(lastEventId);
		// The absolute lifetime of the sign-in ends the streams that were opened during it, too.
		using var lifetime = new CancellationTokenSource(Shorter(sessions.RemainingLifetime(context.User), Constants.Limits.MaxStreamLifetime), time);
		// Ends when the browser goes away, when the server ends the stream (sign-out, suspension, too many streams, too slow) and when the
		// server stops: it waits up to 30 s for running requests, and the site is down for that long.
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, subscription.Ended, lifetime.Token, host.ApplicationStopping);
		var cancellation = stop.Token;
		try
		{
			// A sign-out between the cookie check and the subscription has not seen this stream, so ask once more.
			if (sessions.Authenticate(context.User) is null)
			{
				context.Response.StatusCode = StatusCodes.Status401Unauthorized;
				return;
			}

			await sse.OpenAsync(context);
			foreach (var frame in subscription.Initial)
				await sse.WriteFrameAsync(context.Response, frame.Id, frame.Data, cancellation);

			await sse.PumpAsync(
				subscription.Live,
				async frame =>
				{
					await sse.WriteFrameAsync(context.Response, frame.Id, frame.Data, cancellation);
					subscription.Written(frame);
				},
				() => sse.WritePingAsync(context.Response, cancellation),
				TimeSpan.FromSeconds(options.Value.Link.PingSeconds),
				cancellation);
		}
		catch (OperationCanceledException)
		{
			// Client went away, or the server ended the stream.
		}
		catch (IOException)
		{
			// Connection dropped mid-write.
		}
		finally
		{
			hub.Unsubscribe(subscription);
		}
	}

	private static TimeSpan Shorter(TimeSpan first, TimeSpan second)
	{
		return first < second ? first : second;
	}
}
