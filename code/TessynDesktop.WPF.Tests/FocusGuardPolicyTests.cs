using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.Tests.Fakes;

namespace TessynDesktop.WPF.Tests;

/// <summary>
/// The Focus guard's rules (FR.6.26; TC.DS.77, TC.DS.79, TC.DS.80, TC.DS.81, TC.DS.83, TC.DS.84): arming, the user's own switch within 1 000 ms,
/// take-back, the limits and which keys are held.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class FocusGuardPolicyTests
{
	private const int VkA = 0x41, VkAlt = 0x12, VkLeftAlt = 0xA4, VkLeftWin = 0x5B, VkRightWin = 0x5C, VkEscape = 0x1B;

	private readonly ManualTimeProvider _time = new();
	private readonly FocusGuardPolicy _policy;

	public FocusGuardPolicyTests()
	{
		_time.Advance(TimeSpan.FromSeconds(10));   // the clock does not start at a recent switch
		_policy = new FocusGuardPolicy(_time);
	}

	private static FocusGuardKey Key(int vk, bool up = false, bool injected = false, bool ctrl = false) => new(vk, 0x1E, false, up, injected, ctrl);

	private FocusGuardArmChange Arm(bool holdKeys = true) => _policy.Update(true, holdKeys, true, true, FakeFocusGuardNative.OwnHandle);

	private void Wait(int ms) => _time.Advance(TimeSpan.FromMilliseconds(ms));

	[Fact]
	public void Arms_OnlyWhileTheSettingIsOn_AGuardedInputIsFocused_AndTessynIsInFront()
	{
		Assert.Equal(FocusGuardArmChange.None, _policy.Update(false, true, true, true, FakeFocusGuardNative.OwnHandle));
		Assert.Equal(FocusGuardArmChange.None, _policy.Update(true, true, false, true, FakeFocusGuardNative.OwnHandle));
		Assert.Equal(FocusGuardArmChange.None, _policy.Update(true, true, true, false, IntPtr.Zero));
		Assert.False(_policy.IsArmed);

		Assert.Equal(FocusGuardArmChange.Armed, Arm());
		Assert.True(_policy.IsArmed);
		Assert.Equal(FakeFocusGuardNative.OwnHandle, _policy.OwnForeground);
		Assert.Equal(FocusGuardArmChange.None, Arm());   // already armed
	}

	[Fact]
	public void Disarms_WhenTheFocusMovesOrTheSettingIsTurnedOff_ButNotWhenTessynLosesTheForeground()
	{
		Arm();
		Assert.Equal(FocusGuardArmChange.None, _policy.Update(true, true, true, false, IntPtr.Zero));   // a window not in front: the hooks decide
		Assert.True(_policy.IsArmed);

		Assert.Equal(FocusGuardArmChange.Disarmed, _policy.Update(true, true, false, true, FakeFocusGuardNative.OwnHandle));
		Arm();
		Assert.Equal(FocusGuardArmChange.Disarmed, _policy.Update(false, true, true, true, FakeFocusGuardNative.OwnHandle));
		Assert.False(_policy.IsArmed);
	}

	[Fact]
	public void NotArmed_ForegroundChangesAreIgnored()
	{
		Assert.Equal(FocusGuardVerdict.NotArmed, _policy.OnForegroundChanged(FakeFocusGuardNative.Foreign()));
		Assert.False(_policy.OnKey(Key(VkA), FakeFocusGuardNative.Foreign()));
	}

	[Fact]
	public void AnUnexplainedTakeover_IsTakenBack_AndTheGuardStaysArmed()
	{
		Arm();

		Assert.Equal(FocusGuardVerdict.TakeBack, _policy.OnForegroundChanged(FakeFocusGuardNative.Foreign()));
		Assert.True(_policy.IsArmed);
		Assert.True(_policy.IsTakeoverPending);

		_policy.OnTakeBackResult(true);
		Assert.Equal(FocusGuardVerdict.Own, _policy.OnForegroundChanged(FakeFocusGuardNative.Own()));
		Assert.True(_policy.IsArmed);
		Assert.False(_policy.IsTakeoverPending);
	}

	[Fact]
	public void AFailedTakeBack_DisarmsTheGuard()
	{
		Arm();
		_policy.OnForegroundChanged(FakeFocusGuardNative.Foreign());

		_policy.OnTakeBackResult(false);

		Assert.False(_policy.IsArmed);
	}

	[Theory]
	[InlineData(999, FocusGuardVerdict.UserSwitch)]
	[InlineData(1000, FocusGuardVerdict.UserSwitch)]
	[InlineData(1001, FocusGuardVerdict.TakeBack)]
	public void AClickOutsideTessyn_MakesTheNextSecondsChangeTheUsers(int afterMs, FocusGuardVerdict expected)
	{
		Arm();
		_policy.OnMouseDown(insideOwnWindow: false, injected: false);
		Wait(afterMs);

		Assert.Equal(expected, _policy.OnForegroundChanged(FakeFocusGuardNative.Foreign()));
		Assert.Equal(expected == FocusGuardVerdict.TakeBack, _policy.IsArmed);
	}

	public static TheoryData<string, Action<FocusGuardPolicy>, FocusGuardVerdict> SwitchInputs() => new()
	{
		{ "click outside", p => p.OnMouseDown(false, false), FocusGuardVerdict.UserSwitch },
		{ "Alt", p => p.OnKey(Key(VkAlt), FakeFocusGuardNative.Own()), FocusGuardVerdict.UserSwitch },
		{ "left Alt (Alt+Tab)", p => p.OnKey(Key(VkLeftAlt), FakeFocusGuardNative.Own()), FocusGuardVerdict.UserSwitch },
		{ "left Win", p => p.OnKey(Key(VkLeftWin), FakeFocusGuardNative.Own()), FocusGuardVerdict.UserSwitch },
		{ "right Win", p => p.OnKey(Key(VkRightWin), FakeFocusGuardNative.Own()), FocusGuardVerdict.UserSwitch },
		{ "Ctrl+Esc", p => p.OnKey(Key(VkEscape, ctrl: true), FakeFocusGuardNative.Own()), FocusGuardVerdict.UserSwitch },
		{ "Tessyn opens something outside", p => p.NoteUserSwitch(), FocusGuardVerdict.UserSwitch },
		{ "click inside Tessyn", p => p.OnMouseDown(true, false), FocusGuardVerdict.TakeBack },
		{ "injected click", p => p.OnMouseDown(false, true), FocusGuardVerdict.TakeBack },
		{ "injected Alt", p => p.OnKey(Key(VkAlt, injected: true), FakeFocusGuardNative.Own()), FocusGuardVerdict.TakeBack },
		{ "Alt released only", p => p.OnKey(Key(VkAlt, up: true), FakeFocusGuardNative.Own()), FocusGuardVerdict.TakeBack },
		{ "Esc without Ctrl", p => p.OnKey(Key(VkEscape), FakeFocusGuardNative.Own()), FocusGuardVerdict.TakeBack },
		{ "a letter", p => p.OnKey(Key(VkA), FakeFocusGuardNative.Own()), FocusGuardVerdict.TakeBack },
	};

	[Theory]
	[MemberData(nameof(SwitchInputs))]
	public void OnlyRealSwitchInput_CountsAsTheUsersSwitch(string input, Action<FocusGuardPolicy> act, FocusGuardVerdict expected)
	{
		Arm();
		act(_policy);
		Wait(200);

		Assert.True(expected == _policy.OnForegroundChanged(FakeFocusGuardNative.Foreign()), input);
	}

	[Fact]
	public void TessynsOwnWindows_AreNeverTakenBackFrom()
	{
		Arm();
		var floating = FakeFocusGuardNative.Own(new IntPtr(0x300));

		Assert.Equal(FocusGuardVerdict.Own, _policy.OnForegroundChanged(floating));
		Assert.True(_policy.IsArmed);
		Assert.Equal(floating.Handle, _policy.OwnForeground);   // the window the foreground goes back to next time
	}

	[Fact]
	public void AnElevatedWindow_OrNoWindow_IsNotFought()
	{
		Arm();
		Assert.Equal(FocusGuardVerdict.CannotTakeBack, _policy.OnForegroundChanged(FakeFocusGuardNative.Foreign(elevated: true)));
		Assert.False(_policy.IsArmed);

		Arm();
		Assert.Equal(FocusGuardVerdict.CannotTakeBack, _policy.OnForegroundChanged(FocusGuardWindow.None));
		Assert.False(_policy.IsArmed);
	}

	[Fact]
	public void TheSameWindowThreeTimesWithinFiveSeconds_IsGivenUpOnForSixtySeconds()
	{
		var thief = FakeFocusGuardNative.Foreign(0x200);
		Arm();

		Assert.Equal(FocusGuardVerdict.TakeBack, _policy.OnForegroundChanged(thief));
		_policy.OnTakeBackResult(true);
		Wait(1500);
		Assert.Equal(FocusGuardVerdict.TakeBack, _policy.OnForegroundChanged(thief));
		_policy.OnTakeBackResult(true);
		Wait(1500);
		Assert.Equal(FocusGuardVerdict.GaveUp, _policy.OnForegroundChanged(thief));
		Assert.False(_policy.IsArmed);

		Arm();
		Wait(10_000);
		Assert.Equal(FocusGuardVerdict.LeftAlone, _policy.OnForegroundChanged(thief));
		Assert.False(_policy.OnKey(Key(VkA), thief));

		Arm();
		Assert.Equal(FocusGuardVerdict.TakeBack, _policy.OnForegroundChanged(FakeFocusGuardNative.Foreign(0x400)));   // another window still is
		_policy.OnTakeBackResult(true);

		Wait(Constants.FocusGuard.GiveUpMs);
		Assert.Equal(FocusGuardVerdict.TakeBack, _policy.OnForegroundChanged(thief));   // the pause is over
	}

	[Fact]
	public void TakeoversSpreadOverMoreThanFiveSeconds_AreAllTakenBack()
	{
		var thief = FakeFocusGuardNative.Foreign(0x200);
		Arm();

		for (var i = 0; i < 5; i++)
		{
			Assert.Equal(FocusGuardVerdict.TakeBack, _policy.OnForegroundChanged(thief));
			_policy.OnTakeBackResult(true);
			Wait(3000);
		}
	}

	[Fact]
	public void Keys_AreHeldOnlyWhileAnotherWindowHasTakenOver()
	{
		var thief = FakeFocusGuardNative.Foreign();
		Assert.False(_policy.OnKey(Key(VkA), thief));   // not armed

		Arm();
		Assert.False(_policy.OnKey(Key(VkA), FakeFocusGuardNative.Own()));
		Assert.True(_policy.OnKey(Key(VkA), thief));   // the takeover is not processed yet: held all the same
		Assert.True(_policy.OnKey(Key(VkA, up: true), thief));
		Assert.False(_policy.OnKey(Key(VkA, injected: true), thief));
		Assert.False(_policy.OnKey(Key(VkLeftAlt), thief));   // part of a switch: never held ...
		Assert.False(_policy.OnKey(Key(VkA), thief));   // ... and the switch makes the next second the user's
	}

	[Fact]
	public void KeysTypedAfterTheTakeBack_WaitBehindTheHeldKeysUntilTheyAreReplayed()
	{
		var thief = FakeFocusGuardNative.Foreign();
		Arm();
		_policy.OnForegroundChanged(thief);
		Assert.True(_policy.OnKey(Key(VkA), thief));

		_policy.OnTakeBackResult(true);
		Assert.True(_policy.OnKey(Key(VkA), FakeFocusGuardNative.Own()));   // Tessyn is in front, the replay is not done yet

		_policy.CompleteReplay();
		Assert.False(_policy.OnKey(Key(VkA), FakeFocusGuardNative.Own()));
	}

	[Fact]
	public void HoldingOff_NoKeyIsHeld()
	{
		Arm(holdKeys: false);
		_policy.OnForegroundChanged(FakeFocusGuardNative.Foreign());

		Assert.False(_policy.OnKey(Key(VkA), FakeFocusGuardNative.Foreign()));
		_policy.OnTakeBackResult(true);
		Assert.False(_policy.OnKey(Key(VkA), FakeFocusGuardNative.Own()));
	}
}
