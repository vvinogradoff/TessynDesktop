namespace TessynDesktop.Services;

/// <summary>
/// The question of FR.16.10, "the resolved model of the caller's running turn", which the orchestration policy asks. The answer comes from the turn
/// journal's in-memory index (FR.36.1): there is one registry of running turns, and nothing to track here.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface ITurnModelRegistry
{
	/// <summary>True when a turn is running on the node; <paramref name="modelId"/> is its model (null for <c>default</c>).</summary>
	bool TryGetRunning(string nodeId, out string? modelId);
}
