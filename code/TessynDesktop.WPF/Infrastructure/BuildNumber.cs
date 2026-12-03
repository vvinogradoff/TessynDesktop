using System.Reflection;

namespace TessynDesktop.WPF.Infrastructure;

/// <summary>
/// The build number the title bar shows: <c>v1.2.0.N</c> for a release build (assembly build number N &gt; 0, FR.35), otherwise when the running assembly
/// was written, as <c>yyyyMM.dd.HHmm</c> (the Avalonia client's format).
/// </summary>
/// <remarks>Created by Claude</remarks>
public static class BuildNumber
{
	/// <summary>The build number of <paramref name="assembly"/>: <c>v1.2.0.N</c> for a release build (FR.35, build number N &gt; 0), otherwise its write time; empty when its file cannot be found.</summary>
	public static string Read(Assembly assembly)
	{
		var release = FormatRelease(AppVersion.Read(assembly));
		if (release is not null)
			return release;

		try
		{
			var location = assembly.Location;
			return !string.IsNullOrEmpty(location) && File.Exists(location)
				? File.GetLastWriteTime(location).ToString(Constants.TitleBar.BuildNumberFormat)
				: string.Empty;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
		{
			return string.Empty;
		}
	}

	/// <summary><c>v&lt;version&gt;</c> when <paramref name="version"/> carries a build number above zero (its fourth part); otherwise <c>null</c>.</summary>
	public static string? FormatRelease(Version? version)
		=> version is { Revision: > 0 }
			? Constants.Release.TagPrefix + version
			: null;
}
