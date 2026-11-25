using Microsoft.Extensions.Logging;

namespace TessynDesktop.WPF.Services;

/// <summary>
/// <see cref="IOriginalFileLauncher"/>: the checks before the original of a file leaves Tessyn (FR.26.10). The name must be acceptable and decides open or
/// folder through <see cref="ExternalOpenPolicy"/> (an extension listed in any preview group lifts the never-launched list). The
/// path must be a local absolute one: a drive letter, no UNC or device path, no alternate data stream, not on a network drive, not reached through a
/// symbolic link or junction (the file or any folder above it), and the file must exist. Anything else is <see cref="OriginalOpenResult.Unreachable"/>
/// and the caller falls back to the cache copy.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class SystemOriginalFileLauncher : IOriginalFileLauncher
{
	private readonly ExternalOpenPolicy _policy;
	private readonly IShellStarter _starter;
	private readonly IPreviewSettingsService _settings;
	private readonly PreviewGroupMatcher _matcher;
	private readonly ILogger<SystemOriginalFileLauncher> _logger;

	public SystemOriginalFileLauncher(ExternalOpenPolicy policy, IShellStarter starter, IPreviewSettingsService settings, PreviewGroupMatcher matcher, ILogger<SystemOriginalFileLauncher> logger)
	{
		_policy = policy;
		_starter = starter;
		_settings = settings;
		_matcher = matcher;
		_logger = logger;
	}

	public OriginalOpenResult TryOpenOriginal(string? absolutePath)
	{
		if (string.IsNullOrWhiteSpace(absolutePath))
			return OriginalOpenResult.Unreachable;

		var lifted = _matcher.MatchFile(_settings.Groups, absolutePath) != null;   // an extension listed in any preview group was registered on purpose (FR.26.10)
		var decision = _policy.Decide(absolutePath, lifted);
		if (decision == ExternalOpenDecision.Refused)
		{
			_logger.LogWarning("Refused to open a file with an unacceptable name");
			return OriginalOpenResult.Refused;
		}

		var full = Reachable(absolutePath);
		if (full == null)
		{
			_logger.LogInformation("The original file cannot be opened safely or is missing; the caller may use the cache copy");
			return OriginalOpenResult.Unreachable;
		}

		if (decision == ExternalOpenDecision.ShowInFolder)
		{
			_logger.LogInformation("A program or script is not started; showing its folder ({Extension})", Path.GetExtension(full));
			return _starter.ShowInFolder(full) ? OriginalOpenResult.ShownInFolder : OriginalOpenResult.Failed;
		}

		return _starter.OpenFile(full) ? OriginalOpenResult.Opened : OriginalOpenResult.Failed;
	}

	/// <summary>The normalised full path when it is a local absolute file that exists and is not reached through a link; null otherwise.</summary>
	private static string? Reachable(string path)
	{
		try
		{
			var text = path.Trim();
			if (text.Length < 3 || !char.IsAsciiLetter(text[0]) || text[1] != ':' || text[2] is not ('\\' or '/'))
				return null;   // relative, UNC (\\server), device (\\?\ and \\.\) and rooted-without-drive paths

			var full = Path.GetFullPath(text);
			if (full.Length < 3 || full.IndexOf(':', 2) >= 0)
				return null;   // an alternate data stream in any segment

			if (new DriveInfo(full[..1]).DriveType is DriveType.Network or DriveType.NoRootDirectory or DriveType.Unknown)
				return null;

			if (!File.Exists(full) || IsLink(new FileInfo(full)))
				return null;

			for (var folder = new DirectoryInfo(Path.GetDirectoryName(full)!); folder != null; folder = folder.Parent)
			{
				if (IsLink(folder))
					return null;
			}

			return full;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return null;   // cannot be inspected: do not launch
		}
	}

	/// <summary>A symbolic link or junction (a cloud placeholder is a reparse point too, but not a link).</summary>
	private static bool IsLink(FileSystemInfo info) => info.Attributes.HasFlag(FileAttributes.ReparsePoint) && info.LinkTarget != null;
}
