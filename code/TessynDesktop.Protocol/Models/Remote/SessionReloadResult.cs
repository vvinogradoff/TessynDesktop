namespace TessynDesktop.Models.Remote;

/// <summary>Answer of <c>session.reload</c> (FR.11.15).</summary>
/// <param name="Reloaded">A live streaming process was stopped; false when none was alive. Either way the session's resumability-cache entry was cleared.</param>
/// <remarks>Created by Claude</remarks>
public sealed record SessionReloadResult(bool Reloaded);
