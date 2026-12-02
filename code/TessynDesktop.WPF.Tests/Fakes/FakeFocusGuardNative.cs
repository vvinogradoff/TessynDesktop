using TessynDesktop.WPF.Services;

namespace TessynDesktop.WPF.Tests.Fakes;

/// <summary>An <see cref="IFocusGuardNative"/> that records every call; the test sets the window in front and drives the sink as the hooks would.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class FakeFocusGuardNative : IFocusGuardNative
{
	public static readonly IntPtr OwnHandle = new(0x100);

	public List<string> Calls { get; } = [];

	public List<FocusGuardKey> Sent { get; } = [];

	public IFocusGuardSink? Sink { get; private set; }

	/// <summary>The window <see cref="DescribeForeground"/> reports; Tessyn's main window by default.</summary>
	public FocusGuardWindow Foreground { get; set; } = Own();

	public bool InstallSucceeds { get; set; } = true;

	public bool TakeBackSucceeds { get; set; } = true;

	public bool HooksInstalled { get; private set; }

	public bool Locked { get; private set; }

	public static FocusGuardWindow Own(IntPtr? handle = null) => new(handle ?? OwnHandle, true, false, "TessynDesktop.WPF", "Tessyn");

	public static FocusGuardWindow Foreign(int handle = 0x200, string process = "Updater", string title = "Update available", bool elevated = false) =>
		new(new IntPtr(handle), false, elevated, process, title);

	public void Start(IFocusGuardSink sink)
	{
		Sink = sink;
		Calls.Add("start");
	}

	public bool InstallHooks()
	{
		Calls.Add("install");
		HooksInstalled = InstallSucceeds;
		return InstallSucceeds;
	}

	public void RemoveHooks()
	{
		Calls.Add("remove");
		HooksInstalled = false;
	}

	public void LockForeground()
	{
		Calls.Add("lock");
		Locked = true;
	}

	public void UnlockForeground()
	{
		Calls.Add("unlock");
		Locked = false;
	}

	public FocusGuardWindow DescribeForeground() => Foreground;

	public bool TakeForeground(IntPtr window)
	{
		Calls.Add("take:" + window.ToInt64().ToString("X"));
		if (TakeBackSucceeds)
			Foreground = Own(window);
		return TakeBackSucceeds;
	}

	public void SendKeys(IReadOnlyList<FocusGuardKey> keys)
	{
		Calls.Add("send:" + keys.Count);
		Sent.AddRange(keys);
	}

	public void Dispose() => Calls.Add("dispose");
}
