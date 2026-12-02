namespace Tessyn.Web.Models;

/// <summary>One notification to deliver: what the service worker shows, plus how the push service should treat it.</summary>
/// <param name="Title">The notification heading.</param>
/// <param name="Body">The notification text.</param>
/// <param name="Tag">Notifications with the same tag replace each other (and so collapse repeats).</param>
/// <param name="NodeId">The session to open on a click; null opens the app.</param>
/// <param name="ItemId">The Focus item, for the click target.</param>
/// <param name="IsUrgent">High urgency (critical and ask).</param>
/// <remarks>Created by Claude</remarks>
public sealed record PushMessage(string Title, string Body, string Tag, string? NodeId, string? ItemId, bool IsUrgent);
