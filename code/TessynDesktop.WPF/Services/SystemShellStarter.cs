using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace TessynDesktop.WPF.Services;

/// <summary><see cref="IShellStarter"/> over ShellExecute and <c>explorer.exe</c>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class SystemShellStarter : IShellStarter
{
	private readonly ILogger<SystemShellStarter> _logger;

	public SystemShellStarter(ILogger<SystemShellStarter> logger) => _logger = logger;

	public bool OpenFile(string fullPath)
	{
		try
		{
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
