using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using TessynDesktop.WPF.Services;

namespace TessynDesktop.WPF.Infrastructure;

/// <summary>
/// <see cref="IFocusGuardNative"/> over Win32 (FR.6.26). The foreground event hook and the low-level mouse and keyboard hooks run on one dedicated thread with its own
/// message loop (FR.6.26.10): on the UI thread their callbacks would wait behind layout and rendering, and Windows drops a low-level hook that answers late.
/// The hooks exist only between <see cref="InstallHooks"/> and <see cref="RemoveHooks"/>.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class Win32FocusGuardNative : IFocusGuardNative
{
	private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(2);

	private readonly uint _ownProcessId = (uint)Environment.ProcessId;
	private readonly ConcurrentDictionary<uint, bool> _ownProcesses = new();
	private readonly ManualResetEventSlim _threadReady = new(false);
	private readonly object _requestGate = new();
	private readonly ManualResetEventSlim _requestDone = new(false);
	private readonly bool _selfElevated;
	private IFocusGuardSink? _sink;
	private Thread? _thread;
	private uint _threadId;
	private bool _requestResult;
	private WinEventProc? _foregroundProc;   // kept alive for the native hooks
	private HookProc? _mouseProc;
	private HookProc? _keyboardProc;
	private IntPtr _foregroundHook;
	private IntPtr _mouseHook;
	private IntPtr _keyboardHook;
	private bool _disposed;

	public Win32FocusGuardNative()
	{
		_selfElevated = IsProcessElevated(GetCurrentProcess()) == true;
		_ownProcesses[_ownProcessId] = true;
	}

	public void Start(IFocusGuardSink sink)
	{
		if (_thread != null)
			return;

		_sink = sink;
		_thread = new Thread(Run) { IsBackground = true, Name = Constants.FocusGuard.HookThreadName };
		_thread.Start();
		_threadReady.Wait(RequestTimeout);
	}

	public bool InstallHooks() => Request(WmInstall);

	public void RemoveHooks() => Request(WmRemove);

	public void LockForeground() => LockSetForegroundWindow(LsfwLock);

	public void UnlockForeground() => LockSetForegroundWindow(LsfwUnlock);

	public FocusGuardWindow DescribeForeground() => Describe(GetForegroundWindow());

	public bool TakeForeground(IntPtr window)
	{
		if (window == IntPtr.Zero || !IsWindow(window))
			return false;

		// The foreground belongs to another thread's input; attached to it for the moment of the switch, SetForegroundWindow is allowed (as TestWindowFocusGuard does).
		var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
		var ownThread = GetCurrentThreadId();
		var attached = foregroundThread != 0 && foregroundThread != ownThread && AttachThreadInput(ownThread, foregroundThread, true);
		try
		{
			BringWindowToTop(window);
			SetForegroundWindow(window);
		}
		finally
		{
			if (attached)
				AttachThreadInput(ownThread, foregroundThread, false);
		}

		return IsOwnHandle(GetForegroundWindow());
	}

	public void SendKeys(IReadOnlyList<FocusGuardKey> keys)
	{
		if (keys.Count == 0)
			return;

		var inputs = new Input[keys.Count];
		for (var i = 0; i < keys.Count; i++)
		{
			var key = keys[i];
			inputs[i] = new Input
			{
				Type = InputKeyboard,
				Data = new InputUnion
				{
					Keyboard = new KeyboardInput
					{
						VirtualKey = (ushort)key.VirtualKey,
						ScanCode = (ushort)key.ScanCode,
						Flags = (key.IsUp ? KeyEventKeyUp : 0) | (key.Extended ? KeyEventExtendedKey : 0),
					},
				},
			};
		}

		if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) != inputs.Length)
			throw new Win32Exception(Marshal.GetLastWin32Error());
	}

	public void Dispose()
	{
		if (_disposed)
			return;

		_disposed = true;
		UnlockForeground();
		if (_thread != null && _threadId != 0)
		{
			PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
			_thread.Join(RequestTimeout);
		}

		_threadReady.Dispose();
		_requestDone.Dispose();
	}

	/// <summary>Runs <paramref name="message"/> on the hook thread and waits for it (hooks must be set and removed on the thread that owns them).</summary>
	private bool Request(uint message)
	{
		if (_threadId == 0 || _disposed)
			return false;

		lock (_requestGate)
		{
			_requestDone.Reset();
			if (!PostThreadMessage(_threadId, message, IntPtr.Zero, IntPtr.Zero))
				return false;

			return _requestDone.Wait(RequestTimeout) && _requestResult;
		}
	}

	private void Run()
	{
		_threadId = GetCurrentThreadId();
		PeekMessage(out _, IntPtr.Zero, 0, 0, PmNoRemove);   // creates the thread's message queue before anyone posts to it
		_threadReady.Set();

		while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
		{
			if (msg.Hwnd == IntPtr.Zero && msg.Message is WmInstall or WmRemove)
			{
				_requestResult = msg.Message == WmInstall ? InstallOnThread() : RemoveOnThread();
				_requestDone.Set();
				continue;
			}

			TranslateMessage(ref msg);
			DispatchMessage(ref msg);
		}

		RemoveOnThread();
	}

	private bool InstallOnThread()
	{
		_foregroundProc ??= OnForegroundEvent;
		_mouseProc ??= OnMouseHook;
		_keyboardProc ??= OnKeyboardHook;
		var module = GetModuleHandle(null);
		if (_foregroundHook == IntPtr.Zero)
			_foregroundHook = SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero, _foregroundProc, 0, 0, WinEventOutOfContext);
		if (_mouseHook == IntPtr.Zero)
			_mouseHook = SetWindowsHookEx(WhMouseLowLevel, _mouseProc, module, 0);
		if (_keyboardHook == IntPtr.Zero)
			_keyboardHook = SetWindowsHookEx(WhKeyboardLowLevel, _keyboardProc, module, 0);

		return _foregroundHook != IntPtr.Zero && _mouseHook != IntPtr.Zero && _keyboardHook != IntPtr.Zero;
	}

	private bool RemoveOnThread()
	{
		if (_foregroundHook != IntPtr.Zero)
			UnhookWinEvent(_foregroundHook);
		if (_mouseHook != IntPtr.Zero)
			UnhookWindowsHookEx(_mouseHook);
		if (_keyboardHook != IntPtr.Zero)
			UnhookWindowsHookEx(_keyboardHook);

		_foregroundHook = _mouseHook = _keyboardHook = IntPtr.Zero;
		return true;
	}

	private void OnForegroundEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint eventThread, uint eventTime)
	{
		if (idObject != ObjIdWindow)
			return;

		_sink?.OnForegroundChanged(Describe(hwnd));
	}

	private IntPtr OnMouseHook(int code, IntPtr wParam, IntPtr lParam)
	{
		if (code >= 0 && (int)wParam is WmLeftButtonDown or WmRightButtonDown or WmMiddleButtonDown or WmXButtonDown)
		{
			var data = Marshal.PtrToStructure<MouseHookData>(lParam);
			var under = GetAncestor(WindowFromPoint(data.Point), GaRoot);
			_sink?.OnMouseDown(IsOwnHandle(under), (data.Flags & LlmhfInjected) != 0);
		}

		return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
	}

	private IntPtr OnKeyboardHook(int code, IntPtr wParam, IntPtr lParam)
	{
		if (code >= 0 && _sink != null)
		{
			var data = Marshal.PtrToStructure<KeyboardHookData>(lParam);
			var key = new FocusGuardKey(
				(int)data.VirtualKey,
				(int)data.ScanCode,
				(data.Flags & LlkhfExtended) != 0,
				(data.Flags & LlkhfUp) != 0,
				(data.Flags & LlkhfInjected) != 0,
				(GetAsyncKeyState(VkControl) & KeyDownBit) != 0);
			var foreground = GetForegroundWindow();
			var lite = new FocusGuardWindow(foreground, IsOwnHandle(foreground), false, string.Empty, string.Empty);
			if (_sink.OnKey(key, lite))
				return new IntPtr(1);   // held: not delivered
		}

		return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
	}

	private FocusGuardWindow Describe(IntPtr hwnd)
	{
		var root = hwnd == IntPtr.Zero ? IntPtr.Zero : GetAncestor(hwnd, GaRoot);
		if (root == IntPtr.Zero)
			return FocusGuardWindow.None;

		GetWindowThreadProcessId(root, out var pid);
		var name = ProcessName(pid);
		var own = IsOwnProcess(pid, name);
		var elevated = !own && !_selfElevated && IsElevated(pid);
		return new FocusGuardWindow(root, own, elevated, name, WindowTitle(root));
	}

	private bool IsOwnHandle(IntPtr hwnd)
	{
		if (hwnd == IntPtr.Zero)
			return false;

		GetWindowThreadProcessId(hwnd, out var pid);
		return pid == _ownProcessId || (_ownProcesses.TryGetValue(pid, out var own) && own);
	}

	/// <summary>FR.6.26.4: this process, the daemon host, or a process this process started (WebView2, a terminal), up to <see cref="Constants.FocusGuard.MaxParentDepth"/> levels.</summary>
	private bool IsOwnProcess(uint pid, string name)
	{
		if (_ownProcesses.TryGetValue(pid, out var known))
			return known;

		var own = string.Equals(name, Constants.FocusGuard.HostProcessName, StringComparison.OrdinalIgnoreCase) || IsDescendantOfSelf(pid);
		_ownProcesses[pid] = own;
		return own;
	}

	private bool IsDescendantOfSelf(uint pid)
	{
		var parents = ParentMap();
		for (var depth = 0; depth < Constants.FocusGuard.MaxParentDepth && parents.TryGetValue(pid, out var parent) && parent != 0 && parent != pid; depth++)
		{
			if (parent == _ownProcessId)
				return true;

			pid = parent;
		}

		return false;
	}

	private static Dictionary<uint, uint> ParentMap()
	{
		var map = new Dictionary<uint, uint>();
		var snapshot = CreateToolhelp32Snapshot(Th32CsSnapProcess, 0);
		if (snapshot == InvalidHandle)
			return map;

		try
		{
			var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
			for (var more = Process32FirstW(snapshot, ref entry); more; more = Process32NextW(snapshot, ref entry))
				map[entry.ProcessId] = entry.ParentProcessId;
		}
		finally
		{
			CloseHandle(snapshot);
		}

		return map;
	}

	private static string ProcessName(uint pid)
	{
		var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
		if (process == IntPtr.Zero)
			return string.Empty;

		try
		{
			var buffer = new char[1024];
			var length = buffer.Length;
			return QueryFullProcessImageNameW(process, 0, buffer, ref length) ? Path.GetFileNameWithoutExtension(new string(buffer, 0, length)) : string.Empty;
		}
		finally
		{
			CloseHandle(process);
		}
	}

	/// <summary>FR.6.26.7: a process that runs elevated, or that cannot be inspected, cannot be taken back from by a non-elevated Tessyn.</summary>
	private static bool IsElevated(uint pid)
	{
		var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
		if (process == IntPtr.Zero)
			return true;

		try
		{
			return IsProcessElevated(process) != false;
		}
		finally
		{
			CloseHandle(process);
		}
	}

	/// <summary>True or false for the process's token; null when the token could not be read.</summary>
	private static bool? IsProcessElevated(IntPtr process)
	{
		if (!OpenProcessToken(process, TokenQuery, out var token))
			return null;

		try
		{
			return GetTokenInformation(token, TokenElevationClass, out var elevation, sizeof(int), out _) ? elevation != 0 : null;
		}
		finally
		{
			CloseHandle(token);
		}
	}

	private static string WindowTitle(IntPtr hwnd)
	{
		var buffer = new char[256];
		var length = GetWindowTextW(hwnd, buffer, buffer.Length);
		return length > 0 ? new string(buffer, 0, length) : string.Empty;
	}
}
