namespace TessynDesktop.Models;

/// <summary>A background task of a streaming session, as the CLI reported it (FR.36.2, FR.36.6).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnJournalBackgroundTaskModel
{
	/// <summary>The CLI's task id.</summary>
	public string Id { get; set; } = string.Empty;

	/// <summary>The task's description, quoted in the resume prompt.</summary>
	public string Description { get; set; } = string.Empty;
}
