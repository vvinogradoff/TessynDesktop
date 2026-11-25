namespace TessynDesktop.WPF.Services;

/// <summary>How a request to open an original file in the OS default app ended.</summary>
/// <remarks>Created by Claude</remarks>
public enum OriginalOpenResult
{
	/// <summary>The default app was started on the file.</summary>
	Opened,

	/// <summary>The file is a program, script or shortcut: it was not started; its folder opened with the file selected.</summary>
	ShownInFolder,

	/// <summary>The original cannot be reached safely or does not exist (no local path, UNC, stream, link, missing): the caller may fall back to the cache copy.</summary>
	Unreachable,

	/// <summary>The file name is not acceptable (control or spoofing characters, a non-ASCII extension): nothing happens.</summary>
	Refused,

	/// <summary>The shell could not start the app or Explorer.</summary>
	Failed,
}

/// <summary>
/// Opens the <b>original</b> of a file the session named in the OS default app (FR.26.10), under the checks that make that safe. The preview-cache copy goes
/// through <see cref="IExternalFileLauncher"/>, which is unchanged.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface IOriginalFileLauncher
{
	/// <summary>Opens <paramref name="absolutePath"/> (the full path the daemon resolved) in the default app, or its folder for a program or script.</summary>
	OriginalOpenResult TryOpenOriginal(string? absolutePath);
}
