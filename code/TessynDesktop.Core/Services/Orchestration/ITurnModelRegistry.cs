using System;

namespace TessynDesktop.Services;

/// <summary>
/// The resolved model of each running turn, in memory only (FR.16.10). Both turn paths record it at turn start and clear it when the turn ends;
/// the orchestration policy reads it to find the caller's domain and tier.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface ITurnModelRegistry
{
	/// <summary>Records the resolved model of the turn running on <paramref name="nodeId"/>; null means <c>default</c>. Disposing clears the entry, and is safe to repeat.</summary>
	IDisposable Track(string nodeId, string? modelId);

	/// <summary>True when a turn is running on the node; <paramref name="modelId"/> is its model (null for <c>default</c>).</summary>
	bool TryGetRunning(string nodeId, out string? modelId);
}
