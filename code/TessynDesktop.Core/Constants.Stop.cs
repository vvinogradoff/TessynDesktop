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
		public const string SentNowUnconfirmedFormat = "[Sent now] the running turn ended before the message was confirmed; it is sent again as its own turn: \"{0}\"";

		/// <summary>Added to a worker's message that goes into the running turn (args: name, node id): the worker gets no answer by itself (FR.15.3).</summary>
		public const string WorkerMessageNoteFormat =
			"\n\n[Message from your worker '{0}' (nodeId={1}), received during your turn. This turn's answer is not sent back to it: use send_to_session if it needs a reply.]";

		/// <summary>What a worker's send_to_session returns when its message went into the running turn (arg = the session's name).</summary>
		public const string DeliveredIntoTurnFormat = "Delivered into the running turn of '{0}'. It writes to you if a reply is needed.";

		public const string LabelYou = "you";
		public const string LabelWeb = "web";
		public const string LabelTelegram = "Telegram";
		public const string LabelSchedule = "schedule";
		public const string LabelWorkerResults = "worker results";
		public const string LabelFocus = "Focus answers";
		public const string UnknownSupervisor = "supervisor";

		public const int FirstLineMaxChars = 80;

		/// <summary>How often a message that waits beside a running streaming turn is tried again (FR.12.41).</summary>
		public static readonly System.TimeSpan InjectRetry = System.TimeSpan.FromSeconds(1);

		/// <summary>How long Stop waits for a cancelled turn to write its last lines before it writes its own.</summary>
		public static readonly System.TimeSpan TurnEndWait = System.TimeSpan.FromSeconds(15);

		public const string SelfStopRefusal = "A session cannot stop itself; finish the turn instead.";

		public const string StopSessionDescription =
			"Stop a session: cancels its running turn and every message queued behind it, stops its workers, and holds its pending deliveries until it gets a new message.";
	}
}
