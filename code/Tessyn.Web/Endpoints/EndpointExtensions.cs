namespace Tessyn.Web.Endpoints;

/// <summary>Maps every Tessyn.Web endpoint group.</summary>
/// <remarks>Created by Claude</remarks>
public static class EndpointExtensions
{
	public static WebApplication MapTessynEndpoints(this WebApplication app)
	{
		app.MapHealthEndpoints();
		app.MapAuthEndpoints();
		app.MapSiteEndpoints();
		app.MapAccountEndpoints();
		app.MapAdminEndpoints();
		app.MapRpcEndpoints();
		app.MapEventsEndpoints();
		app.MapLinkEndpoints();
		app.MapAttachmentEndpoints();
		app.MapPushEndpoints();
		app.MapGoEndpoints();
		app.MapSpaFallback();
		return app;
	}
}
