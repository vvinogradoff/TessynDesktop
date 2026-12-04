using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Serilog;

namespace TessynDesktop.Services;

/// <summary>
/// Makes Windows end the daemon before its children at logoff or shutdown (FR.36.1): the first shutdown range for applications, 0x3FF, where the default is
/// 0x280. A failure is logged and never stops the start.
/// </summary>
/// <remarks>Created by Claude</remarks>
public static class ShutdownPriority
{
	/// <summary>The shutdown level (the first range for applications).</summary>
	public const uint FirstApplicationLevel = 0x3FF;

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetProcessShutdownParameters(uint level, uint flags);

	/// <summary>Sets the level for this process. Returns false (and logs a warning) when Windows refuses.</summary>
	public static bool Apply()
	{
		try
		{
			if (SetProcessShutdownParameters(FirstApplicationLevel, 0))
				return true;
			Log.Warning("SetProcessShutdownParameters failed: {Error}", new Win32Exception(Marshal.GetLastWin32Error()).Message);
		}
		catch (Exception ex)
		{
			Log.Warning(ex, "SetProcessShutdownParameters could not be called");
		}
		return false;
	}
}
