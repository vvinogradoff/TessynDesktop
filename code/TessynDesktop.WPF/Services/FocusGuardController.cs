using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using TessynDesktop.WPF.State;

namespace TessynDesktop.WPF.Services;

/// <summary>
/// The Focus guard (FR.6.26): keeps other apps from taking the typing focus from Tessyn's guarded inputs while letting the user switch away.
/// It reads the settings (item 8), arms and disarms through <see cref="FocusGuardPolicy"/> (item 2), locks the foreground (item 3), takes it back (item 4),
/// holds and replays keys (item 6) and writes one log line per blocked takeover (item 9). The hooks exist only while armed (item 10).
/// Contains no WPF types: the WPF side feeds it the keyboard focus and activation and carries out <see cref="IFocusGuardUi"/>.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class FocusGuardController : IFocusGuardSink, IFocusGuardIntent, IDisposable
{
	private readonly IFocusGuardNative _native;
	private readonly FocusGuardPolicy _policy;
	private readonly IClientSettingsStore _store;
	private readonly IFocusGuardUi _ui;
	private readonly ILogger<FocusGuardController> _logger;
	private readonly TimeProvider _time;
	private readonly ConcurrentQueue<FocusGuardKey> _held = new();
	private readonly ITimer _holdTimer;
	private FocusGuardSettings _settings = new();
	private bool _guardedInputFocused;
	private bool _started;
	private bool _disposed;

	public FocusGuardController(IFocusGuardNative native, FocusGuardPolicy policy, IClientSettingsStore store, IFocusGuardUi ui, ILogger<FocusGuardController> logger, TimeProvider time)
	{
		_native = native;
		_policy = policy;
		_store = store;
		_ui = ui;
		_logger = logger;
		_time = time;
		_holdTimer = time.CreateTimer(_ => _ui.Post(OnHoldTimeout), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
	}

	/// <summary>True while the guard is armed.</summary>
	public bool IsArmed => _policy.IsArmed;

	/// <summary>The number of keys held right now.</summary>
	public int HeldKeyCount => _held.Count;

	/// <summary>Reads the settings and starts the hook thread (no hook yet); call once on the UI thread after the main window exists.</summary>
	public void Start()
	{
		if (_started)
			return;

		_started = true;
		_settings = _store.Get<FocusGuardSettings>();
		_store.Changed += OnSettingsChanged;
		_native.Start(this);
		Evaluate();
	}

	/// <summary>UI thread: whether a guarded input holds the keyboard focus (a deactivation of the window does not count as a move, FR.6.26.2).</summary>
	public void SetGuardedInputFocused(bool focused)
	{
		_guardedInputFocused = focused;
		Evaluate();
	}

	/// <summary>UI thread: one of Tessyn's windows was activated or deactivated.</summary>
	public void OnActivationChanged() => Evaluate();

	/// <summary>FR.6.26.5: Tessyn opens something outside it, or minimises or closes its window.</summary>
	public void NoteOwnSwitch() => _policy.NoteUserSwitch();

	public void OnForegroundChanged(FocusGuardWindow window)
	{
		var verdict = _policy.OnForegroundChanged(window);
		switch (verdict)
		{
			case FocusGuardVerdict.NotArmed:
			case FocusGuardVerdict.Own:
				return;
			case FocusGuardVerdict.TakeBack:
				var started = _time.GetTimestamp();
				var succeeded = _native.TakeForeground(_policy.OwnForeground);
				_policy.OnTakeBackResult(succeeded);
				_ui.Post(() => AfterTakeBack(window, succeeded, started));
				return;
			default:
				var at = _time.GetTimestamp();
				_ui.Post(() => AfterAllowed(window, verdict, at));
				return;
		}
	}

	public void OnMouseDown(bool insideOwnWindow, bool injected) => _policy.OnMouseDown(insideOwnWindow, injected);

	public bool OnKey(FocusGuardKey key, FocusGuardWindow foreground)
	{
		if (!_policy.OnKey(key, foreground))
			return false;

		var first = _held.IsEmpty;
		_held.Enqueue(key);
		if (first)
			_holdTimer.Change(TimeSpan.FromMilliseconds(Constants.FocusGuard.HoldTimeoutMs), Timeout.InfiniteTimeSpan);
		return true;
	}

	public void Dispose()
	{
		if (_disposed)
			return;

		_disposed = true;
		_store.Changed -= OnSettingsChanged;
		_policy.Disarm();
		_holdTimer.Dispose();
		_native.Dispose();
	}

	private void OnSettingsChanged(object? sender, ClientSettingsChangedEventArgs e)
	{
		if (e.Section != Constants.SettingsSections.FocusGuard)
			return;

		_ui.Post(() =>
		{
			_settings = _store.Get<FocusGuardSettings>();
			Evaluate();
		});
	}

	/// <summary>FR.6.26.2: re-reads the conditions and applies an arm or disarm.</summary>
	private void Evaluate()
	{
		if (!_started || _disposed)
			return;

		var foreground = _native.DescribeForeground();
		var change = _policy.Update(_settings.KeepTypingFocus, _settings.KeepTypingFocus && _settings.HoldKeys, _guardedInputFocused, foreground.IsOwn, foreground.Handle);
		if (change == FocusGuardArmChange.Armed)
			OnArmed();
		else if (change == FocusGuardArmChange.Disarmed)
			OnDisarmed();
	}

	private void OnArmed()
	{
		if (!_native.InstallHooks())
		{
			_logger.LogWarning(Constants.FocusGuard.HooksFailedLog);
			_policy.Disarm();
			_native.RemoveHooks();
			return;
		}

		_native.LockForeground();
		_logger.LogDebug(Constants.FocusGuard.ArmedLog);
	}

	private void OnDisarmed()
	{
		_native.RemoveHooks();
		_native.UnlockForeground();
		ReleaseHeld();
		_logger.LogDebug(Constants.FocusGuard.DisarmedLog);
	}

	private void AfterTakeBack(FocusGuardWindow window, bool succeeded, long started)
	{
		if (!succeeded)
		{
			var count = _held.Count;
			OnDisarmed();
			LogTakeover(window, Constants.FocusGuard.OutcomeTakeBackFailed, started, count);
			return;
		}

		_ui.RestoreFocus();
		_ui.Defer(() =>
		{
			var held = DrainHeld();
			Send(held);
			_policy.CompleteReplay();   // keys typed from now on follow the replayed ones
			if (_policy.IsArmed)
				_native.LockForeground();   // Windows lifted the lock while the other window held the foreground
			LogTakeover(window, Constants.FocusGuard.OutcomeTakenBack, started, held.Count);
		});
	}

	private void AfterAllowed(FocusGuardWindow window, FocusGuardVerdict verdict, long at)
	{
		var count = _held.Count;
		OnDisarmed();
		var outcome = verdict switch
		{
			FocusGuardVerdict.CannotTakeBack => Constants.FocusGuard.OutcomeCannotTakeBack,
			FocusGuardVerdict.GaveUp => Constants.FocusGuard.OutcomeGaveUp,
			FocusGuardVerdict.LeftAlone => Constants.FocusGuard.OutcomeLeftAlone,
			_ => null,   // the user's own switch is not a takeover
		};
		if (outcome != null)
			LogTakeover(window, outcome, at, count);
	}

	/// <summary>FR.6.26.6: the foreground was not back in time; the held keys go to the window in front, as without the guard.</summary>
	private void OnHoldTimeout()
	{
		if (_held.IsEmpty || _native.DescribeForeground().IsOwn)
			return;

		var held = DrainHeld();
		Send(held);
		_logger.LogInformation(Constants.FocusGuard.HoldTimeoutLog, Constants.FocusGuard.HoldTimeoutMs, held.Count);
	}

	private void ReleaseHeld() => Send(DrainHeld());

	private List<FocusGuardKey> DrainHeld()
	{
		_holdTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
		var keys = new List<FocusGuardKey>();
		while (_held.TryDequeue(out var key))
			keys.Add(key);
		return keys;
	}

	private void Send(List<FocusGuardKey> keys)
	{
		if (keys.Count == 0)
			return;

		try
		{
			_native.SendKeys(keys);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Focus guard: replaying {Count} held key(s) failed", keys.Count);
		}
	}

	private void LogTakeover(FocusGuardWindow window, string outcome, long started, int heldKeys) =>
		_logger.LogInformation(Constants.FocusGuard.TakeoverLog, window.ProcessName, window.Title, outcome, (long)_time.GetElapsedTime(started).TotalMilliseconds, heldKeys);
}
