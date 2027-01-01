using System.Globalization;
using Tessyn.Web.Models;

namespace Tessyn.Web.Endpoints;

/// <summary>The error answers of the account endpoints: a sentence for the user and a code for the client.</summary>
/// <remarks>Created by Claude</remarks>
public static class ErrorResults
{
	public static IResult Error(int status, string message, string code)
	{
		return Results.Json(new ErrorResponse(message, code), statusCode: status);
	}

	/// <summary>429 with Retry-After in whole seconds.</summary>
	public static IResult Throttled(HttpResponse response, TimeSpan retryAfter, string message)
	{
		response.Headers[Constants.Auth.RetryAfterHeader] = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
		return Error(StatusCodes.Status429TooManyRequests, message, Constants.ErrorCodes.Throttled);
	}
}
