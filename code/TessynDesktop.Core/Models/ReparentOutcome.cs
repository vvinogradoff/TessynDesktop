namespace TessynDesktop.Models;

/// <summary>How <see cref="TessynDesktop.Services.ISessionRegistry.ReparentSession"/> ended (FR.15.24).</summary>
/// <remarks>Created by Claude</remarks>
public enum ReparentOutcome
{
	/// <summary>The session was re-parented.</summary>
	Moved,

	/// <summary>The session or the new supervisor is no longer in the tree.</summary>
	NotInTree,

	/// <summary>The session has workers now; nothing changed.</summary>
	HasWorkers,

	/// <summary>The new depth would exceed <c>MaxOrchestrationDepth</c>; nothing changed.</summary>
	DepthLimit,
}
