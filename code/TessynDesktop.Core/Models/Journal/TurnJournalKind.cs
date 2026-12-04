using System.Text.Json.Serialization;

namespace TessynDesktop.Models;

/// <summary>What a journaled turn was, which decides how its result is routed after a resume (FR.36.2, FR.36.5).</summary>
/// <remarks>Created by Claude</remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TurnJournalKind
{
	/// <summary>The User's own turn (desktop, web, Telegram).</summary>
	User,

	/// <summary>A schedule's turn (FR.14); the record keeps the composed prompt.</summary>
	Schedule,

	/// <summary>A mailbox delivery (FR.15.12); the record keeps the composed prompt and its note.</summary>
	MailboxDelivery,

	/// <summary>An elevated-run outcome turn (FR.15.19); the record keeps the composed prompt and its note.</summary>
	ElevatedOutcome,

	/// <summary>The first turn of a worker created by <c>spawn_session</c>.</summary>
	WorkerSpawn,

	/// <summary><c>send_to_session</c> in wait mode.</summary>
	WorkerSendWait,

	/// <summary><c>send_to_session</c> in async mode.</summary>
	WorkerSendAsync,

	/// <summary>A task of <c>orchestrate_parallel</c>.</summary>
	WorkerParallel,

	/// <summary>An item of <c>orchestrate_pipeline</c>.</summary>
	WorkerPipeline,

	/// <summary>An idle streaming session with background tasks (FR.36.6); there is no turn, only the task list.</summary>
	BackgroundTasks,
}
