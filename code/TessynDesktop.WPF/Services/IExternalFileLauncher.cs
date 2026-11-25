namespace TessynDesktop.WPF.Services;

/// <summary>Opens the preview-cache copy of a file in the system's default app (the fallback of FR.26.10 when the original cannot be reached); programs and scripts never.</summary>
/// <remarks>Created by Claude</remarks>
public interface IExternalFileLauncher
{
	/// <summary>Opens <paramref name="path"/> when <see cref="ExternalOpenPolicy"/> allows its type (not on the never-launched list) and the file is inside the preview cache; false when refused or the launch failed.</summary>
	bool TryOpen(string path);
}
