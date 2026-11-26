namespace TessynDesktop.WPF.Services;

/// <summary>The Windows side of the Focus guard (FR.6.26): the foreground lock, the hooks on their own thread, the take-back and the replay of held keys.</summary>
/// <remarks>Created by Claude</remarks>
public interface IFocusGuardNative : IDisposable
{
	/// <summary>Starts the hook thread; <paramref name="sink"/> receives the hooks' events. No hook is installed yet.</summary>
	void Start(IFocusGuardSink sink);

	/// <summary>Installs the foreground, mouse and keyboard hooks (FR.6.26.10: only while armed); returns false when one could not be installed.</summary>
	bool InstallHooks();

	/// <summary>Removes the hooks.</summary>
	void RemoveHooks();

	/// <summary>FR.6.26.3: <c>LockSetForegroundWindow(LSFW_LOCK)</c>.</summary>
	void LockForeground();

	/// <summary>FR.6.26.3: <c>LockSetForegroundWindow(LSFW_UNLOCK)</c>.</summary>
	void UnlockForeground();

	/// <summary>The window in front now, and whether it is one of Tessyn's.</summary>
	FocusGuardWindow DescribeForeground();

	/// <summary>FR.6.26.4: brings <paramref name="window"/> back to the front; true when it is in front afterwards.</summary>
	bool TakeForeground(IntPtr window);

	/// <summary>FR.6.26.6: sends the held keys, in order, to the window that has the keyboard focus.</summary>
	void SendKeys(IReadOnlyList<FocusGuardKey> keys);
}
