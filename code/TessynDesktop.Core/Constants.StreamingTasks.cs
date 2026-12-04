namespace TessynDesktop;

public static partial class Constants
{
	/// <summary>The journal records of a streaming session's background work (FR.36.6, S4).</summary>
	/// <remarks>Created by Claude</remarks>
	public static class StreamingTasks
	{
		/// <summary>The clean prompt of a turn the CLI started when a background task finished; {0} is the task's summary.</summary>
		public const string TurnPromptFormat = "A background task finished: {0}";

		/// <summary>The clean prompt when the CLI reported no summary for the finished task.</summary>
		public const string TurnPromptDefault = "A background task finished.";

		/// <summary>The status of a <c>task_notification</c> for a task that was lost, not finished; it gives no prompt.</summary>
		public const string StoppedStatus = "stopped";
	}
}
