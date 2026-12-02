namespace TessynDesktop.WPF.Switch;

/// <summary>The rule that picks the update source (FR.35): the source tree when <c>SourceCodesLocation</c> is set and holds a WPF build, otherwise GitHub releases.</summary>
/// <remarks>Created by Claude</remarks>
public static class UpdateSourceSelector
{
	public static UpdateSource Select(string? sourceLocation)
	{
		if (string.IsNullOrWhiteSpace(sourceLocation))
			return UpdateSource.GitHubReleases;

		return SourceBuilds.FindNewestBuild(sourceLocation, Constants.Switch.WpfProjectFolder, Constants.Switch.WpfAssemblyName) != null
			? UpdateSource.SourceTree
			: UpdateSource.GitHubReleases;
	}
}
