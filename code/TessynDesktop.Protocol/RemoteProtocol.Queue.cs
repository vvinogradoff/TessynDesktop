namespace TessynDesktop.Models.Remote;

public static partial class RemoteProtocol
{
	/// <summary>The session queue of FR.12.40 (ISSUE.018): payload values of its methods.</summary>
	public static class SessionQueue
	{
		public const string StateQueued = "queued";
		public const string StateHeld = "held";

		public const string SendNowInject = "inject";
		public const string SendNowInterrupt = "interrupt";

		public const string OutcomeInjected = "injected";
		public const string OutcomeInterrupted = "interrupted";
		public const string OutcomeNotFound = "notFound";
	}
}
