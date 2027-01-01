using System.Security.Claims;
using Tessyn.Web.Auth;
using Tessyn.Web.Models;
using Tessyn.Web.Push;

namespace Tessyn.Web.Endpoints;

/// <summary>GET /api/push/key, POST /api/push/subscribe and /unsubscribe: the signed-in browser's Web Push subscription.</summary>
/// <remarks>Created by Claude</remarks>
public static class PushEndpoints
{
	public static void MapPushEndpoints(this IEndpointRouteBuilder routes)
	{
		routes.MapGet(Constants.Push.KeyPath, Key).RequireAuthorization();
		routes.MapPost(Constants.Push.SubscribePath, (Delegate)Subscribe).RequireAuthorization();
		routes.MapPost(Constants.Push.UnsubscribePath, (Delegate)Unsubscribe).RequireAuthorization();
	}

	private static IResult Key(VapidKeyStore keys)
	{
		return Results.Json(new PushKeyResponse(keys.Keys.PublicKey));
	}

	private static IResult Subscribe(ClaimsPrincipal user, PushSubscriptionRequest? request, PushSubscriptionStore store, PushEndpointPolicy policy, AuthSessionService sessions)
	{
		var endpoint = request?.Endpoint;
		var p256dh = request?.Keys?.P256dh;
		var auth = request?.Keys?.Auth;
		if (!policy.IsAllowed(endpoint)
			|| string.IsNullOrWhiteSpace(p256dh) || p256dh.Length > Constants.Push.MaxKeyLength
			|| string.IsNullOrWhiteSpace(auth) || auth.Length > Constants.Push.MaxKeyLength)
			return Results.Json(new ErrorResponse(Constants.Push.InvalidSubscriptionMessage), statusCode: StatusCodes.Status400BadRequest);

		if (!store.Add(user.AccountId()!, endpoint!, p256dh, auth))
			return Results.Json(new ErrorResponse(Constants.Push.TooManySubscriptionsMessage), statusCode: StatusCodes.Status409Conflict);

		// A sign-out or suspension between the cookie check and the save has not seen this address, so ask once more.
		if (sessions.Authenticate(user) is null)
		{
			store.Remove(user.AccountId()!, endpoint!);
			return Results.Unauthorized();
		}

		return Results.NoContent();
	}

	private static IResult Unsubscribe(ClaimsPrincipal user, PushUnsubscribeRequest? request, PushSubscriptionStore store)
	{
		if (!IsValidEndpoint(request?.Endpoint))
			return Results.Json(new ErrorResponse(Constants.Push.InvalidSubscriptionMessage), statusCode: StatusCodes.Status400BadRequest);

		store.Remove(user.AccountId()!, request!.Endpoint!);
		return Results.NoContent();
	}

	/// <summary>For removing only, so an address from before the host list can still be taken away.</summary>
	private static bool IsValidEndpoint(string? endpoint)
	{
		return !string.IsNullOrWhiteSpace(endpoint)
			&& endpoint.Length <= Constants.Push.MaxEndpointLength
			&& Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
			&& uri.Scheme == Uri.UriSchemeHttps;
	}
}
