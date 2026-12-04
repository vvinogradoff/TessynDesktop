using System.Text.Json.Serialization;

namespace TessynDesktop.Models;

/// <summary>The turn path a journaled turn ran on; the paths restart differently (FR.36.2).</summary>
/// <remarks>Created by Claude</remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TurnJournalPath
{
	/// <summary>The interactive path (the session view's own turn).</summary>
	Interactive,

	/// <summary>The headless path (<c>ISessionTurnService.RunTurnAsync</c>).</summary>
	Headless,

	/// <summary>A headless turn redirected into a streaming process (FR.19.13).</summary>
	StreamingRedirect,

	/// <summary>A turn the streaming CLI started by itself when a background task finished (FR.36.6, S4).</summary>
	BackgroundTask,
}
