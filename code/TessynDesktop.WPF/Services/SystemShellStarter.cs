using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace TessynDesktop.WPF.Services;

/// <summary><see cref="IShellStarter"/> over ShellExecute and <c>explorer.exe</c>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class SystemShellStarter : IShellStarter
{
	private readonly ILogger<SystemShellStarter> _logger;

	private readonly IFocusGuardIntent? _focusGuard;

	/// <param name="focusGuard">FR.6.26.5: told before a file's app or Explorer starts, so it is not taken back from.</param>
	public SystemShellStarter(ILogger<SystemShellStarter> logger, IFocusGuardIntent? focusGuard = null)
	{
		_logger = logger;
		_focusGuard = focusGuard;
	}

	public bool OpenFile(string fullPath)
	{
		try
		{
			_focusGuard?.NoteOwnSwitch();
			Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true, Verb = "open" })?.Dispose();
			return true;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Opening a file in its default app failed");
			return false;
		}
	}

	public bool ShowInFolder(string fullPath)
	{
		try
		{
			// One argument string: Explorer wants /select,"<path>" and parses its own command line.
			_focusGuard?.NoteOwnSwitch();
			Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = false, Arguments = "/select,\"" + fullPath + "\"" })?.Dispose();
			return true;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Showing a file in its folder failed");
			return false;
		}
	}
}
