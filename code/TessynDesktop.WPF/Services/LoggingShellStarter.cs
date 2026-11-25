using Microsoft.Extensions.Logging;

namespace TessynDesktop.WPF.Services;

/// <summary>
/// <see cref="IShellStarter"/> of a <c>--test-window</c> run: starts nothing (an application or an Explorer window would open on the user's desktop) and
/// logs what it was asked to start, with the full path, so an end-to-end test can assert it.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class LoggingShellStarter : IShellStarter
{
	private readonly ILogger<LoggingShellStarter> _logger;

	public LoggingShellStarter(ILogger<LoggingShellStarter> logger) => _logger = logger;

	public bool OpenFile(string fullPath)
	{
		_logger.LogInformation("Original open requested (test window, nothing started): {Path}", fullPath);
		return true;
	}

	public bool ShowInFolder(string fullPath)
	{
		_logger.LogInformation("Folder open requested (test window, nothing started): {Path}", fullPath);
		return true;
	}
}
