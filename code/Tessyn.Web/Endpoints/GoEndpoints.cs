using System.Net;

namespace Tessyn.Web.Endpoints;

/// <summary>
/// GET /go?u=&lt;https url&gt;[&amp;m=page] (auth required): a hop on our own origin for links the iOS app would otherwise claim
/// through Universal Links (a redirect after a tap is not a Universal Link trigger, so the browser keeps the navigation).
/// Only https targets are followed; the full URL is never logged.
/// </summary>
/// <remarks>Created by Claude</remarks>
public static class GoEndpoints
{
	private const int MaxUrlLength = 4096;
	private const string PageMode = "page";

	public static void MapGoEndpoints(this IEndpointRouteBuilder routes)
	{
		routes.MapGet(Constants.Paths.Go, Go).RequireAuthorization();
	}

	/// <summary>Null unless the text is an absolute https URL with a host and no credentials.</summary>
	public static Uri? ParseTarget(string? raw)
	{
		if (string.IsNullOrWhiteSpace(raw) || raw.Length > MaxUrlLength) return null;
		if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)) return null;
		if (uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)) return null;
		return uri;
	}

	private static IResult Go(HttpContext context)
	{
		var target = ParseTarget(context.Request.Query["u"].ToString());
		if (target is null) return Results.BadRequest();
		context.Response.Headers.CacheControl = "no-store";
		context.Response.Headers["Referrer-Policy"] = "no-referrer";
		var url = target.AbsoluteUri;
		if (context.Request.Query["m"] == PageMode)
		{
			// meta refresh instead of a script: the CSP forbids inline script
			var html = $"<!doctype html><meta charset=\"utf-8\"><meta name=\"referrer\" content=\"no-referrer\"><meta http-equiv=\"refresh\" content=\"0;url={WebUtility.HtmlEncode(url)}\"><title>Opening…</title>";
			return Results.Content(html, "text/html; charset=utf-8");
		}
		return Results.Redirect(url);
	}
}
