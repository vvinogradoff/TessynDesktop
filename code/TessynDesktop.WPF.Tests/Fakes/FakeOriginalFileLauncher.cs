using TessynDesktop.WPF.Services;

namespace TessynDesktop.WPF.Tests.Fakes;

/// <summary>Records the originals asked to open in the OS default app and answers what a test sets.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class FakeOriginalFileLauncher : IOriginalFileLauncher
{
	public List<string?> Requested { get; } = [];

	public OriginalOpenResult Result { get; set; } = OriginalOpenResult.Opened;

	public OriginalOpenResult TryOpenOriginal(string? absolutePath)
	{
		Requested.Add(absolutePath);
		return Result;
	}
}
