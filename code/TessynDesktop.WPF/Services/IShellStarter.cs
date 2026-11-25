namespace TessynDesktop.WPF.Services;

/// <summary>What starts a program for <see cref="SystemOriginalFileLauncher"/>: the shell in a real run, a logger in a <c>--test-window</c> run.</summary>
/// <remarks>Created by Claude</remarks>
public interface IShellStarter
{
	/// <summary>Opens a file with its default association (the "open" verb; never Edit). False when the shell refused or failed.</summary>
	bool OpenFile(string fullPath);

	/// <summary>Opens the file's folder in Explorer with the file selected. False when it could not start.</summary>
	bool ShowInFolder(string fullPath);
}
