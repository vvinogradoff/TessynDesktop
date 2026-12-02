using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.State;
using TessynDesktop.WPF.Tests.Fakes;

namespace TessynDesktop.WPF.Tests;

/// <summary>
/// The Focus guard over a fake native layer (FR.6.26; TC.DS.78, TC.DS.81, TC.DS.83, TC.DS.85, TC.DS.86, TC.DS.87): the lock and the hooks follow the armed state,
/// a takeover is taken back with the focus restored and the held keys replayed, held keys time out, and each blocked takeover writes one log line.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class FocusGuardControllerTests : IDisposable
{
	private const int VkA = 0x41, VkB = 0x42;

	private readonly ManualTimeProvider _time = new();
	private readonly FakeFocusGuardNative _native = new();
	private readonly FakeFocusGuardUi _ui = new();
	private readonly CapturingLogger<FocusGuardController> _log = new();
	private readonly ClientSettingsStore _store = new(new MemoryClientState(), NullLogger<ClientSettingsStore>.Instance);
	private readonly FocusGuardController _guard;

	public FocusGuardControllerTests()
	{
		_time.Advance(TimeSpan.FromSeconds(10));
		_guard = new FocusGuardController(_native, new FocusGuardPolicy(_time), _store, _ui, _log, _time);
		_guard.Start();
	}

	public void Dispose() => _guard.Dispose();

	private static FocusGuardKey Key(int vk, bool up = false) => new(vk, 0x1E, false, up, false, false);

	private int Count(string call) => _native.Calls.Count(c => c == call);

	private IReadOnlyList<string> TakeoverLines => _log.Messages.Where(m => m.Contains("took the foreground")).ToList();

	[Fact]
	public void Start_InstallsNoHook_UntilAGuardedInputHasTheFocus()
	{
		Assert.Equal(["start"], _native.Calls);
		Assert.False(_native.HooksInstalled);
		Assert.False(_guard.IsArmed);
	}

	[Fact]
	public void Arming_LocksAndInstallsTheHooksOnce_DisarmingUnlocksAndRemovesThem()
	{
		_guard.SetGuardedInputFocused(true);
		_guard.SetGuardedInputFocused(true);
		Assert.True(_guard.IsArmed);
		Assert.True(_native.HooksInstalled);
		Assert.True(_native.Locked);
		Assert.Equal(1, Count("install"));
		Assert.Equal(1, Count("lock"));

		_guard.SetGuardedInputFocused(false);
		Assert.False(_guard.IsArmed);
		Assert.False(_native.HooksInstalled);
		Assert.False(_native.Locked);
		Assert.Equal(1, Count("remove"));
		Assert.Equal(1, Count("unlock"));

		_guard.SetGuardedInputFocused(true);   // the focus comes back: locked again
		Assert.Equal(2, Count("lock"));
		Assert.True(_native.HooksInstalled);
	}

	[Fact]
	public void TessynNotInFront_DoesNotArm()
	{
		_native.Foreground = FakeFocusGuardNative.Foreign();

		_guard.SetGuardedInputFocused(true);

		Assert.False(_guard.IsArmed);
		Assert.Equal(0, Count("install"));
	}

	[Fact]
	public void HooksThatCannotBeInstalled_LeaveTheGuardOff_WithAWarning()
	{
		_native.InstallSucceeds = false;

		_guard.SetGuardedInputFocused(true);

		Assert.False(_guard.IsArmed);
		Assert.False(_native.Locked);
		Assert.Contains(_log.Messages, m => m.Contains("could not be installed"));
	}

	[Fact]
	public void TheSettingTurnedOff_DisarmsAtOnce_AndPreventsArming()
	{
		_guard.SetGuardedInputFocused(true);

		_store.Update<FocusGuardSettings>(s => s.KeepTypingFocus = false);
		_ui.RunAll();

		Assert.False(_guard.IsArmed);
		Assert.False(_native.HooksInstalled);
		_guard.OnActivationChanged();
		Assert.False(_guard.IsArmed);

		_store.Update<FocusGuardSettings>(s => s.KeepTypingFocus = true);
		_ui.RunAll();
		Assert.True(_guard.IsArmed);
	}

	[Fact]
	public void ATakeover_IsTakenBack_TheFocusRestored_TheHeldKeysReplayedInOrder_AndLoggedOnce()
	{
		_guard.SetGuardedInputFocused(true);
		var thief = FakeFocusGuardNative.Foreign(process: "Updater", title: "Update available");
		_native.Foreground = thief;
		var sink = _native.Sink!;

		Assert.True(sink.OnKey(Key(VkA), thief));
		Assert.True(sink.OnKey(Key(VkA, up: true), thief));
		sink.OnForegroundChanged(thief);
		Assert.Contains("take:100", _native.Calls);
		Assert.True(sink.OnKey(Key(VkB), FakeFocusGuardNative.Own()));   // typed after the take-back, before the replay: waits behind

		_ui.RunAll();

		Assert.Equal(1, _ui.RestoreCount);
		Assert.Equal([Key(VkA), Key(VkA, up: true), Key(VkB)], _native.Sent);
		Assert.True(_guard.IsArmed);
		Assert.True(_native.Locked);
		Assert.Equal(2, Count("lock"));   // locked again: Windows lifted the lock while the other window was in front
		var line = Assert.Single(TakeoverLines);
		Assert.Contains("Updater \"Update available\"", line);
		Assert.Contains(Constants.FocusGuard.OutcomeTakenBack, line);
		Assert.Contains("3 held key(s)", line);
		Assert.False(sink.OnKey(Key(VkA), FakeFocusGuardNative.Own()));   // delivered normally again
	}

	[Fact]
	public void AFailedTakeBack_ReleasesTheHeldKeys_Disarms_AndLogsIt()
	{
		_guard.SetGuardedInputFocused(true);
		_native.TakeBackSucceeds = false;
		var thief = FakeFocusGuardNative.Foreign();
		_native.Foreground = thief;
		_native.Sink!.OnKey(Key(VkA), thief);

		_native.Sink.OnForegroundChanged(thief);
		_ui.RunAll();

		Assert.False(_guard.IsArmed);
		Assert.False(_native.HooksInstalled);
		Assert.Equal([Key(VkA)], _native.Sent);
		Assert.Contains(Constants.FocusGuard.OutcomeTakeBackFailed, Assert.Single(TakeoverLines));
	}

	[Fact]
	public void HeldKeys_GoToTheWindowInFront_WhenTessynIsNotBackWithinHalfASecond()
	{
		_guard.SetGuardedInputFocused(true);
		var thief = FakeFocusGuardNative.Foreign();
		_native.Foreground = thief;
		_native.Sink!.OnKey(Key(VkA), thief);
		_native.Sink.OnKey(Key(VkB), thief);

		_time.Advance(TimeSpan.FromMilliseconds(Constants.FocusGuard.HoldTimeoutMs - 1));
		_ui.RunAll();
		Assert.Empty(_native.Sent);

		_time.Advance(TimeSpan.FromMilliseconds(1));
		_ui.RunAll();
		Assert.Equal([Key(VkA), Key(VkB)], _native.Sent);
		Assert.Equal(0, _guard.HeldKeyCount);
		Assert.Contains(_log.Messages, m => m.Contains("was not back within 500 ms") && m.Contains("2 held key(s)"));
	}

	[Fact]
	public void TheUsersSwitch_IsAllowed_DisarmsTheGuard_AndIsNotLogged()
	{
		_guard.SetGuardedInputFocused(true);
		_native.Sink!.OnMouseDown(insideOwnWindow: false, injected: false);

		_native.Foreground = FakeFocusGuardNative.Foreign();
		_native.Sink.OnForegroundChanged(_native.Foreground);
		_ui.RunAll();

		Assert.DoesNotContain(_native.Calls, c => c.StartsWith("take:"));
		Assert.False(_guard.IsArmed);
		Assert.False(_native.HooksInstalled);
		Assert.False(_native.Locked);
		Assert.Empty(TakeoverLines);
	}

	[Fact]
	public void ALinkTessynOpens_IsNotTakenBackFrom()
	{
		_guard.SetGuardedInputFocused(true);
		IFocusGuardIntent intent = _guard;

		intent.NoteOwnSwitch();
		_native.Sink!.OnForegroundChanged(FakeFocusGuardNative.Foreign(process: "msedge", title: "Docs"));
		_ui.RunAll();

		Assert.DoesNotContain(_native.Calls, c => c.StartsWith("take:"));
		Assert.False(_guard.IsArmed);
	}

	[Fact]
	public void TessynsOwnWindows_AreNotTakenBackFrom_AndChangeNothing()
	{
		_guard.SetGuardedInputFocused(true);

		_native.Sink!.OnForegroundChanged(FakeFocusGuardNative.Own(new IntPtr(0x300)));
		_ui.RunAll();

		Assert.DoesNotContain(_native.Calls, c => c.StartsWith("take:"));
		Assert.True(_guard.IsArmed);
		Assert.Empty(TakeoverLines);
	}

	[Fact]
	public void AnElevatedWindow_IsNotFought_ButLogged()
	{
		_guard.SetGuardedInputFocused(true);

		_native.Sink!.OnForegroundChanged(FakeFocusGuardNative.Foreign(process: "powershell", title: "Administrator: PowerShell", elevated: true));
		_ui.RunAll();

		Assert.DoesNotContain(_native.Calls, c => c.StartsWith("take:"));
		Assert.False(_guard.IsArmed);
		var line = Assert.Single(TakeoverLines);
		Assert.Contains("powershell", line);
		Assert.Contains(Constants.FocusGuard.OutcomeCannotTakeBack, line);
	}

	[Fact]
	public void GivingUpOnAWindow_IsLogged()
	{
		var thief = FakeFocusGuardNative.Foreign();
		_guard.SetGuardedInputFocused(true);
		for (var i = 0; i < Constants.FocusGuard.FightLimit; i++)
		{
			_native.Foreground = thief;
			_native.Sink!.OnForegroundChanged(thief);
			_ui.RunAll();
			_time.Advance(TimeSpan.FromMilliseconds(500));
		}

		Assert.False(_guard.IsArmed);
		Assert.Contains(Constants.FocusGuard.OutcomeGaveUp, TakeoverLines.Last());
		Assert.Equal(Constants.FocusGuard.FightLimit - 1, _native.Calls.Count(c => c.StartsWith("take:")));
	}

	[Fact]
	public void HoldingTurnedOff_KeysAreDeliveredAsUsual_TheTakeBackStillHappens()
	{
		_store.Update<FocusGuardSettings>(s => s.HoldKeys = false);
		_ui.RunAll();
		_guard.SetGuardedInputFocused(true);
		var thief = FakeFocusGuardNative.Foreign();
		_native.Foreground = thief;

		Assert.False(_native.Sink!.OnKey(Key(VkA), thief));
		_native.Sink.OnForegroundChanged(thief);
		_ui.RunAll();

		Assert.Contains("take:100", _native.Calls);
		Assert.Empty(_native.Sent);
	}
}
