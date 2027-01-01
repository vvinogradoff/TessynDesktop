using Microsoft.Extensions.Options;
using Tessyn.Web.Options;

namespace Tessyn.Web.Hosting;

/// <summary>Where the state files live (accounts, VAPID keys, push subscriptions): the parent of the data protection keys, unless configured otherwise.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class StateDirectory
{
	private const string BackupExtension = ".bak";
	private const string TempExtension = ".tmp";

	public StateDirectory(IOptions<TessynWebOptions> options)
	{
		var value = options.Value;
		if (!string.IsNullOrWhiteSpace(value.StatePath))
		{
			Path = value.StatePath;
			return;
		}

		if (!string.IsNullOrWhiteSpace(value.DataProtectionKeysPath))
			Path = Directory.GetParent(value.DataProtectionKeysPath.TrimEnd('/', '\\'))?.FullName;
	}

	/// <summary>Null when no state directory is configured: the state then lives in memory only.</summary>
	public string? Path { get; }

	public string? FileFor(string fileName)
	{
		return Path is null ? null : System.IO.Path.Combine(Path, fileName);
	}

	/// <summary>The name of the file that keeps the previous version of this one.</summary>
	public static string BackupOf(string fileName)
	{
		return fileName + BackupExtension;
	}

	/// <summary>
	/// Writes the file through a temp file that is flushed to the disk first, so a crash leaves the old or the new content, never a part of it.
	/// Owner-only (mode 600) on Unix. With <paramref name="keepBackup"/> the previous version stays next to it as <c>.bak</c>.
	/// </summary>
	public void Write(string fileName, string content, bool keepBackup = false)
	{
		var path = FileFor(fileName);
		if (path is null)
			return;

		Directory.CreateDirectory(Path!);
		var temp = path + TempExtension;
		var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
		if (!OperatingSystem.IsWindows())
			options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

		using (var stream = new FileStream(temp, options))
		{
			using (var writer = new StreamWriter(stream, leaveOpen: true))
				writer.Write(content);

			stream.Flush(flushToDisk: true);
		}

		if (keepBackup && File.Exists(path))
			File.Copy(path, BackupOf(path), overwrite: true);

		File.Move(temp, path, overwrite: true);
	}
}
