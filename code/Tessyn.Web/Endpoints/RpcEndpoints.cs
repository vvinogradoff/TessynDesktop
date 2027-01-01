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
		using var lease = runtimes.Lease(context.User);
		var runtime = lease.Runtime;
		JsonElement id;
		Task<RpcOutcome> reply;
		// The slot is for reading and handing over; the wait for the desktop's answer happens after it is given back.
		using (await runtime.RpcBodies.EnterAsync(context.RequestAborted))
		{
			var call = await ReadCallAsync(context, allowlist, json);
			if (call.Rejection is { } rejection)
				return Reply(rejection);

			if (call.Delivered)
				return Accept(runtime, call, json);

			id = call.Id;
			reply = runtime.Hub.SendAsync(call.Method, call.Params, context.RequestAborted);
		}

		return Reply(json.BuildResponseFrame(id, await reply));
	}

	private static async Task<RpcCall> ReadCallAsync(HttpContext context, RemoteMethodAllowlist allowlist, WireJson json)
	{
		JsonDocument document;
		try
		{
			document = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
		}
		catch (JsonException)
		{
			return RpcCall.Rejected(json.BuildNullIdErrorFrame(Constants.JsonRpc.ParseError, Constants.JsonRpc.ParseErrorMessage));
		}

		using (document)
		{
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("id", out var idElement)
				|| idElement.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
				return RpcCall.Rejected(json.BuildNullIdErrorFrame(Constants.JsonRpc.InvalidRequest, Constants.JsonRpc.InvalidRequestMessage));

			var id = idElement.Clone();

			var versionOk = !root.TryGetProperty("jsonrpc", out var version)
				|| (version.ValueKind == JsonValueKind.String && version.GetString() == Constants.JsonRpc.Version);
			if (!versionOk
				|| !root.TryGetProperty("method", out var methodElement)
				|| methodElement.ValueKind != JsonValueKind.String)
				return Refused(json, id, Constants.JsonRpc.InvalidRequest, Constants.JsonRpc.InvalidRequestMessage);

			var method = methodElement.GetString()!;
			if (!allowlist.IsAllowed(method))
				return Refused(json, id, Constants.JsonRpc.MethodNotFound, Constants.JsonRpc.MethodNotFoundMessage);

			JsonElement? paramsElement = null;
			if (root.TryGetProperty("params", out var p) && p.ValueKind != JsonValueKind.Null)
			{
				if (p.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
					return Refused(json, id, Constants.JsonRpc.InvalidParams, Constants.JsonRpc.InvalidParamsMessage);

				paramsElement = p.Clone();
			}

			// A mutating call that carries a requestId is delivered in two phases: answered at once with 202, then forwarded in
			// the background with retries; the outcome arrives as a request.progress event (and at GET /api/requests/{id}).
			if (!allowlist.IsMutating(method) || !root.TryGetProperty(Constants.Delivery.RequestIdField, out var requestIdElement))
				return new RpcCall(id, method, paramsElement, false, null);

			var requestId = requestIdElement.ValueKind == JsonValueKind.String ? requestIdElement.GetString() : null;
			return RequestDeliveryService.IsValidRequestId(requestId)
				? new RpcCall(id, method, paramsElement, true, requestId)
				: Refused(json, id, Constants.JsonRpc.InvalidParams, Constants.Delivery.InvalidRequestIdMessage);
		}
	}

	private static RpcCall Refused(WireJson json, JsonElement id, int code, string message)
	{
		return RpcCall.Rejected(json.BuildResponseFrame(id, json.ErrorOutcome(code, message)));
	}

	private static IResult Accept(AccountRuntime runtime, RpcCall call, WireJson json)
	{
		var progress = runtime.Delivery.Accept(call.RequestId!, call.Method, call.Params);
		return progress is null
			? Reply(json.BuildResponseFrame(call.Id, json.ErrorOutcome(Constants.JsonRpc.TooManyRequests, Constants.JsonRpc.TooManyRequestsMessage)))
			: Results.Text(json.Serialize(progress), Constants.ContentTypes.Json, null, StatusCodes.Status202Accepted);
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
