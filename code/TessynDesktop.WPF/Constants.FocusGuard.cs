namespace TessynDesktop.WPF;

/// <remarks>Created by Claude</remarks>
public static partial class Constants
{
	/// <summary>The Focus guard (FR.6.26): other apps cannot take the typing focus from Tessyn's guarded inputs.</summary>
	public static class FocusGuard
	{
		/// <summary>FR.6.26.5: a foreground change this long after a click outside Tessyn, an Alt/Win/Ctrl+Esc press or a Tessyn "open outside" action is the user's (A2: 1 000 ms).</summary>
		public const int UserSwitchWindowMs = 1000;

		/// <summary>FR.6.26.6: held keys are released to the window in front when the foreground is not back within this time.</summary>
		public const int HoldTimeoutMs = 500;

		/// <summary>FR.6.26.7: this many takeovers by the same window within <see cref="FightWindowMs"/> make Tessyn stop fighting it.</summary>
		public const int FightLimit = 3;

		/// <summary>FR.6.26.7: the span in which <see cref="FightLimit"/> takeovers by one window are counted.</summary>
		public const int FightWindowMs = 5000;

		/// <summary>FR.6.26.7: how long Tessyn leaves a window alone after giving up on it.</summary>
		public const int GiveUpMs = 60000;

		/// <summary>Levels of parent processes walked to decide whether a foreground window belongs to a process Tessyn started (WebView2, a terminal).</summary>
		public const int MaxParentDepth = 8;

		/// <summary>The daemon host's process name (no extension): its windows are Tessyn's own (FR.6.26.4).</summary>
		public const string HostProcessName = "TessynDesktop";

		/// <summary>Name of the thread that runs the guard's hooks and their message loop.</summary>
		public const string HookThreadName = "FocusGuardHooks";

		/// <summary>FR.6.26.9: one line per blocked takeover; process, title, outcome, milliseconds since the takeover, held keys.</summary>
		public const string TakeoverLog = "Focus guard: {Process} \"{Title}\" took the foreground; {Outcome} after {Elapsed} ms, {HeldKeys} held key(s)";

		/// <summary>FR.6.26.6: held keys released to the window in front because the foreground did not come back in time.</summary>
		public const string HoldTimeoutLog = "Focus guard: the foreground was not back within {Timeout} ms; {HeldKeys} held key(s) released to the window in front";

		public const string OutcomeTakenBack = "taken back";
		public const string OutcomeTakeBackFailed = "could not take it back";
		public const string OutcomeCannotTakeBack = "cannot take back (elevated, secure desktop or no window)";
		public const string OutcomeGaveUp = "gave up on this window for 60 s";
		public const string OutcomeLeftAlone = "left alone (given up on earlier)";

		public const string ArmedLog = "Focus guard armed";
		public const string DisarmedLog = "Focus guard disarmed";
		public const string HooksFailedLog = "Focus guard: the input hooks could not be installed; the guard stays off until the next arming";
	}
}
