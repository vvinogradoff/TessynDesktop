namespace Tessyn.Web.Models;

/// <summary>What the signed-out pages need to know about this installation.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record SiteResponse(bool RegistrationOpen, string PublicUrl, string? OperatorName, string? ContactEmail);
