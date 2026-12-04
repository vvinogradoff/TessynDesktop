namespace TessynDesktop.WPF;

/// <summary>Texts and UI Automation names of the "After a restart" section of Settings > General (FR.36.7).</summary>
/// <remarks>Created by Claude</remarks>
public static partial class Constants
{
	public static class Resume
	{
		public const string SectionTitle = "After a restart";

		/// <summary>The limits and defaults of FR.36.7 (the daemon enforces the same; they are repeated here because this project does not reference Core).</summary>
		public const bool DefaultEnabled = true;
		public const int DefaultMaxAgeHours = 24;
		public const int MinMaxAgeHours = 1;
		public const int MaxMaxAgeHours = 720;
		public const int DefaultMaxAttempts = 1;
		public const int MinMaxAttempts = 1;
		public const int MaxMaxAttempts = 5;

		/// <summary>The member names in messages about an entry that is not a number or out of range.</summary>
		public const string MaxAgeFieldName = "Maximum age";
		public const string AttemptsFieldName = "Resume attempts per turn";

		/// <summary>The UI Automation names of the controls (set in the view).</summary>
		public const string EnabledAutomationName = "Resume interrupted turns";
		public const string MaxAgeAutomationName = "Maximum age of an interrupted turn (hours)";
		public const string AttemptsAutomationName = "Resume attempts per turn";
	}
}
