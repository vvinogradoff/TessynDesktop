using System.Text.Json;
using Tessyn.Web.Link;
using Tessyn.Web.Models;

namespace Tessyn.Web.Endpoints;

/// <summary>POST /api/rpc: validates one JSON-RPC request from the browser and relays it to the daemon of the signed-in account.</summary>
/// <remarks>Created by Claude</remarks>
public static class RpcEndpoints
{
	public static void MapRpcEndpoints(this IEndpointRouteBuilder routes)
	{
		routes.MapPost(Constants.Paths.Rpc, (Delegate)RelayAsync).RequireAuthorization();
		routes.MapGet(Constants.Paths.Requests, (Delegate)StatusAsync).RequireAuthorization();
	}

	private static async Task<IResult> RelayAsync(
		HttpContext context,
		AccountRuntimes runtimes,
		RemoteMethodAllowlist allowlist,
		WireJson json)
	{
		JsonDocument document;
		try
		{
			document = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
		}
		catch (JsonException)
		{
			return Reply(json.BuildNullIdErrorFrame(Constants.JsonRpc.ParseError, Constants.JsonRpc.ParseErrorMessage));
		}

		using (document)
		{
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
				return Reply(json.BuildNullIdErrorFrame(Constants.JsonRpc.InvalidRequest, Constants.JsonRpc.InvalidRequestMessage));

			if (!root.TryGetProperty("id", out var idElement)
				|| idElement.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
				return Reply(json.BuildNullIdErrorFrame(Constants.JsonRpc.InvalidRequest, Constants.JsonRpc.InvalidRequestMessage));

			var id = idElement.Clone();

			var versionOk = !root.TryGetProperty("jsonrpc", out var version)
				|| (version.ValueKind == JsonValueKind.String && version.GetString() == Constants.JsonRpc.Version);
			if (!versionOk
				|| !root.TryGetProperty("method", out var methodElement)
				|| methodElement.ValueKind != JsonValueKind.String)
				return Reply(json.BuildResponseFrame(id, json.ErrorOutcome(Constants.JsonRpc.InvalidRequest, Constants.JsonRpc.InvalidRequestMessage)));

			var method = methodElement.GetString()!;
			if (!allowlist.IsAllowed(method))
				return Reply(json.BuildResponseFrame(id, json.ErrorOutcome(Constants.JsonRpc.MethodNotFound, Constants.JsonRpc.MethodNotFoundMessage)));

			JsonElement? paramsElement = null;
			if (root.TryGetProperty("params", out var p) && p.ValueKind != JsonValueKind.Null)
			{
				if (p.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
					return Reply(json.BuildResponseFrame(id, json.ErrorOutcome(Constants.JsonRpc.InvalidParams, Constants.JsonRpc.InvalidParamsMessage)));

				paramsElement = p;
			}

			// A mutating call that carries a requestId is delivered in two phases: answered at once with 202, then forwarded in
			// the background with retries; the outcome arrives as a request.progress event (and at GET /api/requests/{id}).
			if (allowlist.IsMutating(method) && root.TryGetProperty(Constants.Delivery.RequestIdField, out var requestIdElement))
			{
				var requestId = requestIdElement.ValueKind == JsonValueKind.String ? requestIdElement.GetString() : null;
				if (!RequestDeliveryService.IsValidRequestId(requestId))
					return Reply(json.BuildResponseFrame(id, json.ErrorOutcome(Constants.JsonRpc.InvalidParams, Constants.Delivery.InvalidRequestIdMessage)));

				using var accepting = runtimes.Lease(context.User);
				var progress = accepting.Runtime.Delivery.Accept(requestId!, method, paramsElement);
				if (progress is null)
					return Reply(json.BuildResponseFrame(id, json.ErrorOutcome(Constants.JsonRpc.TooManyRequests, Constants.JsonRpc.TooManyRequestsMessage)));

				return Results.Text(json.Serialize(progress), Constants.ContentTypes.Json, null, StatusCodes.Status202Accepted);
			}

			using var lease = runtimes.Lease(context.User);
			var outcome = await lease.Runtime.Hub.SendAsync(method, paramsElement, context.RequestAborted);
			return Reply(json.BuildResponseFrame(id, outcome));
		}
	}

	private static IResult StatusAsync(HttpContext context, string requestId, AccountRuntimes runtimes, WireJson json)
	{
		using var lease = runtimes.Lease(context.User);
		var progress = lease.Runtime.Delivery.Find(requestId);
		return progress is null
			? Results.Text(json.Serialize(new ErrorResponse(Constants.Delivery.UnknownRequestMessage)), Constants.ContentTypes.Json, null, StatusCodes.Status404NotFound)
			: Results.Text(json.Serialize(progress), Constants.ContentTypes.Json);
	}

	private static IResult Reply(string body)
	{
		return Results.Text(body, Constants.ContentTypes.Json);
	}
}
