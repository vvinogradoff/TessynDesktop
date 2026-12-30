using System.Net;
using Tessyn.Web.Link;
using Tessyn.Web.Models;

namespace Tessyn.Web.Endpoints;

/// <summary>GET /healthz (no auth): {ok} for everyone, plus the desktop links for loopback callers.</summary>
/// <remarks>Created by Claude</remarks>
public static class HealthEndpoints
{
	public static void MapHealthEndpoints(this IEndpointRouteBuilder routes)
	{
		routes.MapGet(Constants.Paths.Health, (HttpContext context, AccountRuntimes runtimes) =>
		{
			// Whether desktops are online is only disclosed to callers on the box itself (the public sees liveness only).
			var remote = context.Connection.RemoteIpAddress;
			if (remote is null || !IPAddress.IsLoopback(remote))
				return Results.Json(new PublicHealthResponse(true));

			var online = runtimes.OnlineDesktops;
			return Results.Json(new HealthResponse(true, online > 0, online));
		});
	}
}
