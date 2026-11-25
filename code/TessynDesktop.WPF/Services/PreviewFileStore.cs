using TessynDesktop.WPF.Infrastructure;

namespace TessynDesktop.WPF.Services;

/// <summary>
/// The preview cache: files the client wrote for previews (images, video, files to open in the default app), one folder per load,
/// below <see cref="AppPaths.PreviewCacheDirectory"/>. A file is always named <c>content</c> plus an extension from the allowlist (the
/// display name lives in the view model, never on disk), so no name from the daemon, a transcript or a server can reach the file system
/// (reserved device names, trailing dots, directory parts, spoofing characters). The cache is emptied at startup and a load's folder is
/// deleted when it is replaced.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class PreviewFileStore
{
	private const string FileStem = "content";

	private readonly AppPaths _paths;

	public PreviewFileStore(AppPaths paths)
	{
		_paths = paths;
	}

	/// <summary>Deletes everything left from an earlier run.</summary>
	public void Clean()
	{
		try
		{
			if (Directory.Exists(_paths.PreviewCacheDirectory))
				Directory.Delete(_paths.PreviewCacheDirectory, recursive: true);
		}
		catch (IOException)
		{
			// A WebView2 helper may still hold a file; the folder is emptied again next start.
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	/// <summary>
	/// Creates the folder of a new load and returns the path of its file: <c>content</c> + <paramref name="extension"/>. The extension must be
	/// a plain ASCII one that is not on the never-launched list (programs and scripts, FR.26.10); anything else is refused.
	/// </summary>
	public string NewFilePath(string extension)
	{
		if (extension.Length is < 2 or > 8 || extension[0] != '.' || !extension.Skip(1).All(char.IsAsciiLetterOrDigit) || Constants.FileTypes.NeverLaunched.Contains(extension))
			throw new ArgumentException("The extension is not allowed in the preview cache.", nameof(extension));

		var folder = Path.Combine(_paths.PreviewCacheDirectory, Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(folder);
		return Path.Combine(folder, FileStem + extension.ToLowerInvariant());
	}

	/// <summary>Deletes the folder of a load (best effort).</summary>
	public void Delete(string? filePath)
	{
		if (filePath == null)
			return;

		try
		{
			var folder = Path.GetDirectoryName(Path.GetFullPath(filePath));
			var root = Path.GetFullPath(_paths.PreviewCacheDirectory) + Path.DirectorySeparatorChar;
			if (folder != null && (folder + Path.DirectorySeparatorChar).StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(folder))
				Directory.Delete(folder, recursive: true);
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	/// <summary>The URL under which the preview page reaches <paramref name="filePath"/>.</summary>
	public string UrlOf(string filePath)
	{
		var relative = Path.GetRelativePath(_paths.PreviewCacheDirectory, filePath).Replace('\\', '/');
		return $"https://{Constants.Hosts.PreviewHost}/" + string.Join('/', relative.Split('/').Select(Uri.EscapeDataString));
	}
}
