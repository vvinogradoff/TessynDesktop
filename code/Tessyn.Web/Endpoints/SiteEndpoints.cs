using Microsoft.Extensions.Options;
using Tessyn.Web.Hosting;
using Tessyn.Web.Models;
using Tessyn.Web.Options;

namespace Tessyn.Web.Endpoints;

/// <summary>GET /api/site: what anyone may know about this installation.</summary>
/// <remarks>Created by Claude</remarks>
public static class SiteEndpoints
{
	public static void MapSiteEndpoints(this IEndpointRouteBuilder routes)
	{
		routes.MapGet(Constants.Paths.Site, Site);
	}

	private static IResult Site(HttpContext context, IOptions<TessynWebOptions> options, PublicSite site)
	{
		var registration = options.Value.Registration;
		return Results.Json(new SiteResponse(
			registration.Enabled,
			site.UrlFor(context.Request),
			NullIfBlank(registration.OperatorName),
			NullIfBlank(registration.ContactEmail)));
	}

	private static string? NullIfBlank(string value)
	{
		return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
	}
}
