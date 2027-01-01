namespace Tessyn.Web.Models;

/// <summary>An error the browser shows. <paramref name="Code"/> (see <see cref="Constants.ErrorCodes"/>) is for the client's own decisions; it is left out when there is nothing to decide.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ErrorResponse(string Error, string? Code = null);
