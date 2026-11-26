using System.Runtime.InteropServices;

namespace TessynDesktop.WPF.Infrastructure;

/// <summary>Win32 declarations of <see cref="Win32FocusGuardNative"/>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class Win32FocusGuardNative
{
	private const uint WmQuit = 0x0012;
	private const uint WmApp = 0x8000;
	private const uint WmInstall = WmApp + 1;
	private const uint WmRemove = WmApp + 2;
	private const uint PmNoRemove = 0x0000;
	private const uint EventSystemForeground = 0x0003;
	private const uint WinEventOutOfContext = 0x0000;
	private const int ObjIdWindow = 0;
	private const int WhKeyboardLowLevel = 13;
	private const int WhMouseLowLevel = 14;
	private const int WmLeftButtonDown = 0x0201, WmRightButtonDown = 0x0204, WmMiddleButtonDown = 0x0207, WmXButtonDown = 0x020B;
	private const uint LlmhfInjected = 0x01;
	private const uint LlkhfExtended = 0x01, LlkhfInjected = 0x10, LlkhfUp = 0x80;
	private const int VkControl = 0x11;
	private const short KeyDownBit = unchecked((short)0x8000);
	private const uint GaRoot = 2;
	private const uint LsfwLock = 1, LsfwUnlock = 2;
	private const uint InputKeyboard = 1;
	private const uint KeyEventExtendedKey = 0x0001, KeyEventKeyUp = 0x0002;
	private const uint ProcessQueryLimitedInformation = 0x1000;
	private const uint TokenQuery = 0x0008;
	private const int TokenElevationClass = 20;
	private const uint Th32CsSnapProcess = 0x00000002;
	private static readonly IntPtr InvalidHandle = new(-1);

	private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
	private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint eventThread, uint eventTime);

	[StructLayout(LayoutKind.Sequential)]
	private struct Point
	{
		public int X, Y;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Msg
	{
		public IntPtr Hwnd;
		public uint Message;
		public IntPtr WParam;
		public IntPtr LParam;
		public uint Time;
		public Point Point;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MouseHookData
	{
		public Point Point;
		public uint MouseData;
		public uint Flags;
		public uint Time;
		public IntPtr ExtraInfo;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct KeyboardHookData
	{
		public uint VirtualKey;
		public uint ScanCode;
		public uint Flags;
		public uint Time;
		public IntPtr ExtraInfo;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MouseInput
	{
		public int Dx, Dy;
		public uint MouseData;
		public uint Flags;
		public uint Time;
		public IntPtr ExtraInfo;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct KeyboardInput
	{
		public ushort VirtualKey;
		public ushort ScanCode;
		public uint Flags;
		public uint Time;
		public IntPtr ExtraInfo;
	}

	/// <summary>The union of <c>INPUT</c>; the mouse member is there for its size.</summary>
	[StructLayout(LayoutKind.Explicit)]
	private struct InputUnion
	{
		[FieldOffset(0)] public MouseInput Mouse;
		[FieldOffset(0)] public KeyboardInput Keyboard;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Input
	{
		public uint Type;
		public InputUnion Data;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct ProcessEntry
	{
		public uint Size;
		public uint Usage;
		public uint ProcessId;
		public IntPtr DefaultHeapId;
		public uint ModuleId;
		public uint Threads;
		public uint ParentProcessId;
		public int PriorityClassBase;
		public uint Flags;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
	}

	[DllImport("user32.dll")]
	private static extern int GetMessage(out Msg msg, IntPtr hwnd, uint filterMin, uint filterMax);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool PeekMessage(out Msg msg, IntPtr hwnd, uint filterMin, uint filterMax, uint remove);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool TranslateMessage(ref Msg msg);

	[DllImport("user32.dll")]
	private static extern IntPtr DispatchMessage(ref Msg msg);

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

	[DllImport("user32.dll")]
	private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc, uint processId, uint threadId, uint flags);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool UnhookWinEvent(IntPtr hook);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern IntPtr SetWindowsHookEx(int hookId, HookProc proc, IntPtr module, uint threadId);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool UnhookWindowsHookEx(IntPtr hook);

	[DllImport("user32.dll")]
	private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern IntPtr GetModuleHandle(string? moduleName);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool LockSetForegroundWindow(uint lockCode);

	[DllImport("user32.dll")]
	private static extern IntPtr GetForegroundWindow();

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetForegroundWindow(IntPtr hwnd);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool BringWindowToTop(IntPtr hwnd);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool IsWindow(IntPtr hwnd);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool AttachThreadInput(uint attach, uint attachTo, [MarshalAs(UnmanagedType.Bool)] bool doAttach);

	[DllImport("kernel32.dll")]
	private static extern uint GetCurrentThreadId();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

	[DllImport("user32.dll")]
	private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

	[DllImport("user32.dll")]
	private static extern IntPtr WindowFromPoint(Point point);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetWindowTextW(IntPtr hwnd, [Out] char[] text, int maxCount);

	[DllImport("user32.dll")]
	private static extern short GetAsyncKeyState(int virtualKey);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern uint SendInput(uint count, [In] Input[] inputs, int size);

	[DllImport("kernel32.dll")]
	private static extern IntPtr GetCurrentProcess();

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, [Out] char[] name, ref int size);

	[DllImport("advapi32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

	[DllImport("advapi32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetTokenInformation(IntPtr token, int informationClass, out int information, int length, out int returnLength);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool CloseHandle(IntPtr handle);
}
