namespace TessynDesktop;

/// <remarks>Created by Claude</remarks>
public static partial class Constants
{
	/// <summary>Finding the Claude CLI (FR.33.21): the configured <c>ClaudePath</c> is a file, or a bare name on the PATH.</summary>
	public static class ClaudeCli
	{
		/// <summary>The <c>ClaudePath</c> used when the setting is blank (and its default).</summary>
		public const string DefaultPath = "claude";

		/// <summary>How long a probe result is kept; a changed <c>ClaudePath</c> is probed at once.</summary>
		public const int ProbeCacheSeconds = 15;

		public const string PathVariable = "PATH";

		/// <summary>Tried, in order, after a name that has no extension.</summary>
		public static readonly string[] ExecutableExtensions = [".exe", ".cmd", ".bat", ".com"];
	}
}
