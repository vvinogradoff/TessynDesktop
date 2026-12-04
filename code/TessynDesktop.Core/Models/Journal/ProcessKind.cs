using System.Text.Json.Serialization;

namespace TessynDesktop.Models;

/// <summary>Which process a journaled pid belongs to (FR.36.2, FR.36.3 step 2).</summary>
/// <remarks>Created by Claude</remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProcessKind
{
	/// <summary>The <c>claude</c> CLI; an orphan of it is waited for up to 120 s.</summary>
	ClaudeCli,

	/// <summary>The Codex app-server; it exits with its stdin, so recovery waits 5 s.</summary>
	CodexHost,
}
