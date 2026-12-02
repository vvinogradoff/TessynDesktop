namespace TessynDesktop.WPF.Switch;

/// <summary>Where a client takes its updates from (FR.35): never both.</summary>
/// <remarks>Created by Claude</remarks>
public enum UpdateSource
{
	/// <summary>The newest build under <c>SourceCodesLocation</c> (FR.32.3): a developer machine.</summary>
	SourceTree,

	/// <summary>The latest GitHub release (FR.35): an install from the release zip.</summary>
	GitHubReleases,
}
