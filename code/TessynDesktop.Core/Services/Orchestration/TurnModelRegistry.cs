namespace TessynDesktop.Services;

/// <inheritdoc cref="ITurnModelRegistry" />
/// <remarks>A read-only view of <see cref="ITurnJournal"/>; it holds no state of its own (TC.RCV.08). Created by Claude.</remarks>
public sealed class TurnModelRegistry : ITurnModelRegistry
{
	private readonly ITurnJournal _journal;

	public TurnModelRegistry(ITurnJournal journal) => _journal = journal;

	/// <inheritdoc />
	public bool TryGetRunning(string nodeId, out string? modelId) => _journal.TryGetRunning(nodeId, out modelId);
}
