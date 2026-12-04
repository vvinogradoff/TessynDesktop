using System;
using System.Diagnostics;
using Serilog;

namespace TessynDesktop.Services;

/// <summary>Default <see cref="IProcessIdentityChecker"/>: looks at the process table, and trusts a pid only when its start time matches (FR.36.3 step 2).</summary>
/// <remarks>Stateless. Created by Claude.</remarks>
public sealed class ProcessIdentityChecker : IProcessIdentityChecker
{
	private static readonly ILogger Log = Serilog.Log.ForContext<ProcessIdentityChecker>();

	/// <inheritdoc />
	public bool IsAlive(int pid, DateTime startTimeUtc)
	{
		try
		{
			using var process = Process.GetProcessById(pid);
			if (process.HasExited)
				return false;
			var drift = (process.StartTime.ToUniversalTime() - startTimeUtc.ToUniversalTime()).Duration();
			return drift <= TimeSpan.FromSeconds(Constants.TurnRecovery.ProcessStartToleranceSeconds);
		}
		catch (ArgumentException)
		{
			return false;
		}
		catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
		{
			return false;
		}
	}

	/// <inheritdoc />
	public bool TryKillTree(int pid, DateTime startTimeUtc)
	{
		if (!IsAlive(pid, startTimeUtc))
			return true;

		try
		{
			using var process = Process.GetProcessById(pid);
			process.Kill(entireProcessTree: true);
			return process.WaitForExit(TimeSpan.FromSeconds(Constants.TurnRecovery.KillWaitSeconds));
		}
		catch (Exception ex)
		{
			Log.Warning(ex, "Could not stop the orphaned process {Pid}", pid);
			return !IsAlive(pid, startTimeUtc);
		}
	}
}
