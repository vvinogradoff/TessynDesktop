namespace TessynDesktop.WPF;

public static partial class Constants
{
	/// <summary>Stop, its notice and the queue strip (FR.12.38-FR.12.40).</summary>
	public static class QueueTexts
	{
		public const string SendNowInject = "Send now (into the running turn)";
		public const string SendNowInterrupt = "Send now (stops the running turn)";
		public const string HeldHeading = "Held after Stop";
		public const string RemoveName = "Remove queued message";
		public const string DeliverName = "Deliver now";
		public const string DiscardName = "Discard held message";
		public const string Stopped = "Stopped.";
		public const string NotSentOne = "1 message not sent";
		public const string NotSentMany = "{0} messages not sent";
		public const string HeldOne = "1 held until your next message";
		public const string HeldMany = "{0} held until your next message";
		public const string WorkersOne = "1 worker stopped";
		public const string WorkersMany = "{0} workers stopped";
		public const string QueuedAhead = "Queued ({0} ahead)";
		public const string ActionFailed = "The queue action failed: ";

		/// <summary>How long the notice of a Stop stays when nothing is sent.</summary>
		public static readonly System.TimeSpan StopNoticeDuration = System.TimeSpan.FromSeconds(10);
	}
}
