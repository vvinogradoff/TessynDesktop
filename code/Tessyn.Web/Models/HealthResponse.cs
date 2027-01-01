namespace Tessyn.Web.Models;

/// <summary>For callers on the server itself: whether any desktop is connected, and how many.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record HealthResponse(bool Ok, bool LinkOnline, int DesktopsOnline);
