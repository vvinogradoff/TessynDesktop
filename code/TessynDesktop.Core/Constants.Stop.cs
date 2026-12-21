namespace TessynDesktop;

/// <remarks>Created by Claude</remarks>
public static partial class Constants
{
	/// <summary>Stop, hold and the queue strip (FR.12.38-FR.12.40, FR.15.25).</summary>
	public static class Stop
	{
		public const string StoppedPrefix = "[Stopped]";
		public const string SentDuringTurnSuffix = " (sent during the turn)";

		/// <summary>Send now of a message already in the transcript (arg 0 = its first line).</summary>
		public const string SentNowFormat = "[Sent now] into the running turn: \"{0}\"";

		/// <summary>The CLI never echoed an injected message (arg 0 = its first line).</summary>
		public const string SentNowUnconfirmedFormat = "[Sent now] the running turn ended before the message was confirmed; it may not have been read: \"{0}\"";

		public const string LabelYou = "you";
		public const string LabelWeb = "web";
		public const string LabelTelegram = "Telegram";
		public const string LabelSchedule = "schedule";
		public const string LabelWorkerResults = "worker results";
		public const string LabelFocus = "Focus answers";
		public const string UnknownSupervisor = "supervisor";

		public const int FirstLineMaxChars = 80;

		/// <summary>How long Stop waits for a cancelled turn to write its last lines before it writes its own.</summary>
		public static readonly System.TimeSpan TurnEndWait = System.TimeSpan.FromSeconds(15);

		public const string SelfStopRefusal = "A session cannot stop itself; finish the turn instead.";

		public const string StopSessionDescription =
			"Stop a session: cancels its running turn and every message queued behind it, stops its workers, and holds its pending deliveries until it gets a new message.";
	}
}
