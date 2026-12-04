using System.Text.Json.Serialization;

namespace TessynDesktop.Models;

/// <summary>Whether a journaled turn has started (FR.36.1, FR.36.2).</summary>
/// <remarks>Created by Claude</remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TurnJournalState
{
	/// <summary>A send queued behind a running turn; it never started (A11.Q1).</summary>
	Queued,

	/// <summary>The turn holds its session's turn lock and runs.</summary>
	Running,
}
