namespace TessynDesktop.WPF.Services;

/// <summary>
/// The Focus guard's rules (FR.6.26), free of any window or hook so they can be tested with a fake clock:
/// <list type="bullet">
/// <item>when it arms and disarms (item 2);</item>
/// <item>what counts as the user's own switch: a real click outside Tessyn, a real Alt, Win or Ctrl+Esc press, or a Tessyn action that opens something outside it,
/// within <see cref="Constants.FocusGuard.UserSwitchWindowMs"/> (item 5);</item>
/// <item>what to do with a foreground change: take it back, allow it, or leave it alone (items 4 and 7);</item>
/// <item>which keys to hold while another window took over (item 6).</item>
/// </list>
/// Thread-safe: the hooks call it from their own thread, the UI from the UI thread.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class FocusGuardPolicy
{
	private const int VkMenu = 0x12, VkLeftMenu = 0xA4, VkRightMenu = 0xA5;
	private const int VkLeftWin = 0x5B, VkRightWin = 0x5C;
	private const int VkEscape = 0x1B;

	private readonly object _gate = new();
	private readonly TimeProvider _time;
	private readonly Dictionary<IntPtr, List<long>> _takeovers = [];
	private readonly Dictionary<IntPtr, long> _givenUpUntil = [];
	private bool _armed;
	private bool _holdKeys;
	private long? _lastUserSwitchMs;
	private IntPtr _ownForeground;
	private bool _takeoverPending;
	private bool _replayPending;

	public FocusGuardPolicy(TimeProvider time) => _time = time;

	/// <summary>True while the guard is armed (FR.6.26.2).</summary>
	public bool IsArmed
	{
		get
		{
			lock (_gate)
				return _armed;
		}
	}

	/// <summary>True between a foreground change that is taken back and Tessyn's window being in front again.</summary>
	public bool IsTakeoverPending
	{
		get
		{
			lock (_gate)
				return _takeoverPending;
		}
	}

	/// <summary>The last of Tessyn's windows that was in front while armed: the window the foreground is given back to.</summary>
	public IntPtr OwnForeground
	{
		get
		{
			lock (_gate)
				return _ownForeground;
		}
	}

	/// <summary>Milliseconds on the policy's clock.</summary>
	public long NowMs => _time.GetTimestamp() * 1000 / _time.TimestampFrequency;

	/// <summary>
	/// FR.6.26.2: re-reads the conditions. Arms when the setting is on, a guarded input has the keyboard focus and one of Tessyn's windows (<paramref name="foreground"/>) is in front;
	/// disarms when the setting is turned off or the focus moved to another control. A window that is not in front does not disarm it: that is the hooks' decision
	/// (<see cref="OnForegroundChanged"/>), so an unexplained takeover keeps the guard armed.
	/// </summary>
	public FocusGuardArmChange Update(bool enabled, bool holdKeys, bool guardedInputFocused, bool ownWindowInForeground, IntPtr foreground)
	{
		lock (_gate)
		{
			_holdKeys = holdKeys;
			if (_armed && (!enabled || !guardedInputFocused))
				return DisarmLocked();

			if (_armed || !enabled || !guardedInputFocused || !ownWindowInForeground)
				return FocusGuardArmChange.None;

			_armed = true;
			_takeoverPending = false;
			_ownForeground = foreground;
			return FocusGuardArmChange.Armed;
		}
	}

	/// <summary>Disarms the guard (the user switched, a take-back failed, the app is closing).</summary>
	public FocusGuardArmChange Disarm()
	{
		lock (_gate)
			return DisarmLocked();
	}

	/// <summary>FR.6.26.5: Tessyn itself opens something outside it (a link, a file, an editor) or hides its window: the next foreground change is the user's.</summary>
	public void NoteUserSwitch()
	{
		lock (_gate)
			_lastUserSwitchMs = NowMs;
	}

	/// <summary>FR.6.26.5: a mouse button, pen or touch press. Only a real press outside Tessyn's windows counts as a switch.</summary>
	public void OnMouseDown(bool insideOwnWindow, bool injected)
	{
		if (insideOwnWindow || injected)
			return;

		NoteUserSwitch();
	}

	/// <summary>
	/// FR.6.26.5 and FR.6.26.6: a key event from the keyboard hook; <paramref name="foreground"/> is the window in front at that moment (handle and <see cref="FocusGuardWindow.IsOwn"/> suffice).
	/// A real Alt, Win or Ctrl+Esc press counts as a switch and is never held. Returns true when the key must be held: armed, holding on, a window not of Tessyn in front,
	/// no recent switch of the user's and not a window Tessyn gave up on. Injected keys (including Tessyn's own replay) are never held.
	/// </summary>
	public bool OnKey(FocusGuardKey key, FocusGuardWindow foreground)
	{
		var isSwitchKey = IsSwitchKey(key);
		if (isSwitchKey && !key.IsUp && !key.Injected)
			NoteUserSwitch();

		if (isSwitchKey || key.Injected)
			return false;

		lock (_gate)
		{
			if (!_armed || !_holdKeys)
				return false;

			if (_replayPending)
				return true;   // Tessyn is in front again but the held keys are not replayed yet: later keys wait behind them

			if (foreground.IsOwn)
				return false;

			var now = NowMs;
			return !IsRecentSwitch(now) && !IsGivenUp(foreground.Handle, now);
		}
	}

	/// <summary>FR.6.26.4 and FR.6.26.7: the foreground window changed.</summary>
	public FocusGuardVerdict OnForegroundChanged(FocusGuardWindow window)
	{
		lock (_gate)
		{
			if (!_armed)
				return FocusGuardVerdict.NotArmed;

			if (window.IsOwn)
			{
				_ownForeground = window.Handle;
				_takeoverPending = false;
				return FocusGuardVerdict.Own;
			}

			var now = NowMs;
			if (IsRecentSwitch(now))
			{
				DisarmLocked();
				return FocusGuardVerdict.UserSwitch;
			}

			if (window.Handle == IntPtr.Zero || window.IsElevated)
			{
				DisarmLocked();
				return FocusGuardVerdict.CannotTakeBack;
			}

			if (IsGivenUp(window.Handle, now))
			{
				DisarmLocked();
				return FocusGuardVerdict.LeftAlone;
			}

			if (CountTakeover(window.Handle, now) >= Constants.FocusGuard.FightLimit)
			{
				_takeovers.Remove(window.Handle);
				_givenUpUntil[window.Handle] = now + Constants.FocusGuard.GiveUpMs;
				DisarmLocked();
				return FocusGuardVerdict.GaveUp;
			}

			_takeoverPending = true;
			return FocusGuardVerdict.TakeBack;
		}
	}

	/// <summary>The take-back of <see cref="FocusGuardVerdict.TakeBack"/> was tried: on success Tessyn is in front again; a failure disarms the guard.</summary>
	public void OnTakeBackResult(bool succeeded)
	{
		lock (_gate)
		{
			_takeoverPending = false;
			if (succeeded)
				_replayPending = _holdKeys;
			else
				DisarmLocked();
		}
	}

	/// <summary>The held keys were replayed after a take-back: keys are delivered normally again.</summary>
	public void CompleteReplay()
	{
		lock (_gate)
			_replayPending = false;
	}

	private static bool IsSwitchKey(FocusGuardKey key) => key.VirtualKey switch
	{
		VkMenu or VkLeftMenu or VkRightMenu or VkLeftWin or VkRightWin => true,
		VkEscape => key.CtrlDown,
		_ => false,
	};

	private FocusGuardArmChange DisarmLocked()
	{
		_takeoverPending = false;
		_replayPending = false;
		if (!_armed)
			return FocusGuardArmChange.None;

		_armed = false;
		return FocusGuardArmChange.Disarmed;
	}

	private bool IsRecentSwitch(long now) => _lastUserSwitchMs is { } last && now - last <= Constants.FocusGuard.UserSwitchWindowMs;

	private bool IsGivenUp(IntPtr handle, long now)
	{
		if (!_givenUpUntil.TryGetValue(handle, out var until))
			return false;

		if (until > now)
			return true;

		_givenUpUntil.Remove(handle);
		return false;
	}

	/// <summary>Records a takeover by <paramref name="handle"/> and returns how many it made within <see cref="Constants.FocusGuard.FightWindowMs"/>.</summary>
	private int CountTakeover(IntPtr handle, long now)
	{
		if (!_takeovers.TryGetValue(handle, out var times))
			_takeovers[handle] = times = [];

		times.RemoveAll(t => now - t > Constants.FocusGuard.FightWindowMs);
		times.Add(now);
		return times.Count;
	}
}
