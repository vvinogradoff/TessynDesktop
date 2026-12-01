namespace TessynDesktop.WPF;

/// <remarks>Created by Claude</remarks>
public static partial class Constants
{
	/// <summary>The Settings tab "API Models" and its key dialog (FR.34.6, FR.34.7, FR.34.8).</summary>
	public static class ApiModelsSettings
	{
		public const string Title = "API Models";

		/// <summary>The last entry of the API key dropdown (FR.34.6). A key name cannot hold the ellipsis, so it never collides with a stored name.</summary>
		public const string CreateNewKeyLabel = "Create new…";

		public const string ContextWindowHint = "Unset: Claude Code assumes 200,000 tokens.";
		public const string Help = "Hosted models run through the Claude Code CLI; the daemon holds the provider keys, so neither the CLI nor the model sees one. Edits wait for Save.";

		public const string TestCreateNewTooltip = "Save the new key first.";
		public const string TestTooltip = "Checks the row as it is on screen, even unsaved.";
		public const string TestRunning = "Testing…";

		public const string NewRowName = "";
		public const string KeyDialogTitle = "New API key";
		public const string KeyDialogPromptFormat = "Name and value of the key for '{0}'. The value is stored encrypted and is never shown again.";
		public const string ReplaceDialogTitle = "Replace API key value";
		public const string ReplaceDialogPromptFormat = "New value of the key '{0}'. The value is stored encrypted and is never shown again.";

		public const string FixRowsMessage = "Not saved: fix the rows marked below.";
		public const string SaveCancelledMessage = "Save cancelled: nothing was written. Your edits are still here.";
		public const string SomeNotSavedMessage = "Some changes were not saved; see the rows and messages below.";
		public const string KeyStoredFormat = "Key '{0}' stored.";
		public const string KeyDeletedFormat = "Key '{0}' deleted.";
		public const string KeyMissingFormat = "The key '{0}' is not stored.";
		public const string KeyUsedByFormat = "Used by: {0}";
		public const string KeyNotUsed = "Not used by any model";
		public const string KeyNameTakenFormat = "A key named '{0}' already exists.";
		public const string KeyNameGivenAboveFormat = "'{0}' was already given in an earlier dialog of this Save.";

		public const string TestOutcomeFormat = "{0} ({1}). {2}";
		public const string TestFailedFormat = "Test failed: {0}";

		public const string TypeAnthropic = "Anthropic";
		public const string TypeOpenAI = "OpenAI";

		public static readonly (int Value, string Label)[] Tiers =
		[
			(0, "0 Local"), (1, "1 Haiku"), (2, "2 Sonnet"), (3, "3 Opus"), (4, "4 Fable"),
		];
	}
}
