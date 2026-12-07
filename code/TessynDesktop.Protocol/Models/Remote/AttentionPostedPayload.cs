namespace TessynDesktop.Models.Remote;

/// <summary>Params of <c>attention.posted</c>: a new Focus item. No body, no paths; the title is cut to a short length.</summary>
/// <param name="NodeId">The session that posted the item.</param>
/// <param name="SessionName">The session's name, for the notification heading.</param>
/// <param name="ItemId">The item id, <c>A{n}</c>.</param>
/// <param name="Number">The item number in the session's ledger.</param>
/// <param name="Kind">The item kind name: <c>critical</c>, <c>ask</c>, <c>todo</c>, <c>alert</c> or <c>decided</c>.</param>
/// <param name="Title">The item title, cut to about 120 characters.</param>
/// <param name="DesktopAway">True when the desktop showed its screensaver (or no desktop client was connected) at the moment the item was posted; the web relay pushes to the phone only then.</param>
/// <remarks>Created by Claude</remarks>
public sealed record AttentionPostedPayload(string NodeId, string SessionName, string ItemId, int Number, string Kind, string Title, bool DesktopAway);
