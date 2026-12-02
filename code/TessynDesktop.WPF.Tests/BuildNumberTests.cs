using TessynDesktop.WPF.Infrastructure;

namespace TessynDesktop.WPF.Tests;

/// <summary>FR.35: the title bar shows <c>v1.2.0.N</c> for release builds and keeps the last-write stamp otherwise.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class BuildNumberTests
{
	[Fact]
	public void FormatRelease_ShowsVersion_WhenBuildNumberAboveZero()
		=> Assert.Equal("v1.2.0.7", BuildNumber.FormatRelease(new Version(1, 2, 0, 7)));

	[Fact]
	public void FormatRelease_IsNull_WhenBuildNumberIsZero()
		=> Assert.Null(BuildNumber.FormatRelease(new Version(1, 2, 0, 0)));

	[Fact]
	public void FormatRelease_IsNull_WhenVersionMissingOrHasNoRevision()
	{
		Assert.Null(BuildNumber.FormatRelease(null));
		Assert.Null(BuildNumber.FormatRelease(new Version(1, 2, 0)));
	}

	[Fact]
	public void Read_KeepsTimestamp_ForLocalBuild()
	{
		// The test assembly is a local (build number 0) build: the stamp format is yyyyMM.dd.HHmm, not a v-prefixed version.
		var value = BuildNumber.Read(typeof(BuildNumberTests).Assembly);
		Assert.DoesNotContain("v", value);
	}
}
