namespace TessynDesktop.WPF.Services;

/// <summary>What the Focus guard decided about a foreground change (FR.6.26.4 to FR.6.26.7).</summary>
/// <remarks>Created by Claude</remarks>
public enum FocusGuardVerdict
{
	/// <summary>The guard is not armed: nothing to do.</summary>
	NotArmed,

	/// <summary>One of Tessyn's own windows (or processes) came to the front.</summary>
	Own,

	/// <summary>The user switched (or Tessyn opened something outside): allowed, the guard disarms.</summary>
	UserSwitch,

	/// <summary>Not the user's: take the foreground back; the guard stays armed.</summary>
	TakeBack,

	/// <summary>An elevated window, the secure desktop or no window: not fought, the guard disarms.</summary>
	CannotTakeBack,

	/// <summary>The same window took over too often: Tessyn stops fighting it for a while and disarms.</summary>
	GaveUp,

	/// <summary>A window Tessyn gave up on earlier: left alone, the guard disarms.</summary>
	LeftAlone,
}
