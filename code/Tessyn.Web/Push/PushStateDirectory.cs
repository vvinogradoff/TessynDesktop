using Microsoft.Extensions.Options;
using Tessyn.Web.Options;

namespace Tessyn.Web.Push;

/// <summary>Where the push state files live: the same state directory as the auth epoch (the parent of the data protection keys).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class PushStateDirectory
{
	public PushStateDirectory(IOptions<TessynWebOptions> options)
	{
		var value = options.Value;
		if (!string.IsNullOrWhiteSpace(value.Push.StatePath))
		{
			Path = value.Push.StatePath;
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

	/// <summary>Writes the file through a temp file; owner-only (mode 600) on Unix.</summary>
	public void Write(string fileName, string content)
	{
		var path = FileFor(fileName);
		if (path is null)
			return;

		Directory.CreateDirectory(Path!);
		var temp = path + ".tmp";
		File.WriteAllText(temp, content);
		if (!OperatingSystem.IsWindows())
			File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);

		File.Move(temp, path, overwrite: true);
	}
}
