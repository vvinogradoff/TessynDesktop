using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.WPF.Switch;
using TessynDesktop.WPF.Tests.Fakes;

namespace TessynDesktop.WPF.Tests;

/// <summary>FR.35 / TC.REL: download, SHA-256 check, safe unpacking and the pending-release marker.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ReleaseStagerTests : IDisposable
{
	private const string Version = "1.2.0.7";

	private readonly string _updates = Path.Combine(Path.GetTempPath(), "tessyn-release-stage-" + Guid.NewGuid().ToString("N"));

	public void Dispose() => TestDirectory.Delete(_updates);

	private PendingReleaseStore Store => new(_updates, NullLogger.Instance);

	private ReleaseInfo Release => new(new Version(Version), "v" + Version, ReleaseFixtures.ZipName(Version), ReleaseFixtures.ZipUrl(Version), ReleaseFixtures.ZipUrl(Version) + ".sha256");

	private ReleaseStager Stager(FakeHttpHandler handler) => new(new HttpClient(handler), Store, NullLogger.Instance);

	[Fact]
	public async Task TC_REL_15_AGoodRelease_IsStaged_TheZipIsDeleted_AndTheMarkerIsWritten()
	{
		var zip = ReleaseFixtures.Zip(ReleaseFixtures.ValidEntries);

		var result = await Stager(ReleaseFixtures.Server(Version, zip)).StageAsync(Release, CancellationToken.None);

		Assert.True(result.Succeeded, result.Reason);
		var expected = Path.Combine(_updates, Version, "staging");
		Assert.Equal(expected, result.Staging);
		Assert.Equal("client", File.ReadAllText(Path.Combine(expected, "TessynDesktop.WPF.exe")));
		Assert.Equal("host", File.ReadAllText(Path.Combine(expected, "host", "TessynDesktop.exe")));
		Assert.False(File.Exists(Path.Combine(_updates, Version, "release.zip")));
		var marker = Store.Read()!;
		Assert.Equal(new PendingRelease(Version, expected, PendingReleaseState.Staged), marker);
	}

	[Fact]
	public async Task TC_REL_16_AChecksumThatDoesNotMatch_FailsClosed_NothingIsLeftBehind()
	{
		var zip = ReleaseFixtures.Zip(ReleaseFixtures.ValidEntries);

		var result = await Stager(ReleaseFixtures.Server(Version, zip, checksum: new string('0', 64))).StageAsync(Release, CancellationToken.None);

		Assert.False(result.Succeeded);
		Assert.Equal("the checksum does not match", result.Reason);
		Assert.False(Directory.Exists(Path.Combine(_updates, Version)));
		Assert.Null(Store.Read());
	}

	[Fact]
	public async Task TC_REL_16_ACheckSumThatCannotBeRead_FailsClosed()
	{
		var zip = ReleaseFixtures.Zip(ReleaseFixtures.ValidEntries);

		var missing = await Stager(ReleaseFixtures.Server(Version, zip, checksumMissing: true)).StageAsync(Release, CancellationToken.None);
		var garbage = await Stager(ReleaseFixtures.Server(Version, zip, checksum: "not a hash")).StageAsync(Release, CancellationToken.None);

		Assert.Equal("the checksum file could not be read", missing.Reason);
		Assert.Equal("the checksum file could not be read", garbage.Reason);
		Assert.Null(Store.Read());
	}

	[Theory]
	[InlineData("../escape.txt")]
	[InlineData("../../escape.txt")]
	[InlineData("host/../../../escape.txt")]
	[InlineData("C:/Windows/Temp/escape.txt")]
	public async Task TC_REL_17_AnEntryThatLeavesTheStagingFolder_RejectsTheWholeRelease(string entryName)
	{
		var zip = ReleaseFixtures.Zip([.. ReleaseFixtures.ValidEntries, (entryName, "evil")]);

		var result = await Stager(ReleaseFixtures.Server(Version, zip)).StageAsync(Release, CancellationToken.None);

		Assert.False(result.Succeeded);
		Assert.Equal("the archive holds an unsafe path", result.Reason);
		Assert.False(File.Exists(Path.Combine(_updates, "escape.txt")));
		Assert.False(File.Exists(Path.Combine(_updates, Version, "escape.txt")));
		Assert.False(Directory.Exists(Path.Combine(_updates, Version)));
		Assert.Null(Store.Read());
	}

	[Theory]
	[InlineData("TessynDesktop.WPF.exe")]
	[InlineData("host/TessynDesktop.exe")]
	public async Task TC_REL_16_AReleaseWithoutAClientOrHostExecutable_IsRejected(string missing)
	{
		var zip = ReleaseFixtures.Zip(ReleaseFixtures.ValidEntries.Where(e => e.Name != missing).ToArray());

		var result = await Stager(ReleaseFixtures.Server(Version, zip)).StageAsync(Release, CancellationToken.None);

		Assert.False(result.Succeeded);
		Assert.Contains("lacks", result.Reason);
		Assert.Contains(missing.Replace('/', '\\'), result.Reason);
		Assert.Null(Store.Read());
		Assert.False(Directory.Exists(Path.Combine(_updates, Version)));
	}

	[Fact]
	public async Task TC_REL_16_ABrokenZip_WhoseChecksumIsRight_IsRejected()
	{
		var junk = System.Text.Encoding.ASCII.GetBytes("this is not a zip file");

		var result = await Stager(ReleaseFixtures.Server(Version, junk)).StageAsync(Release, CancellationToken.None);

		Assert.Equal("the archive could not be read", result.Reason);
	}

	[Fact]
	public async Task TC_REL_16_ADownloadThatFails_ReportsTheNetworkReason_AndNeverThrows()
	{
		var handler = new FakeHttpHandler(request => request.RequestUri!.ToString().EndsWith(".sha256")
			? FakeHttpHandler.Ok(System.Text.Encoding.ASCII.GetBytes(new string('a', 64)), "text/plain")
			: throw new HttpRequestException("reset"));

		var result = await Stager(handler).StageAsync(Release, CancellationToken.None);

		Assert.Equal("the download did not complete", result.Reason);
		Assert.False(Directory.Exists(Path.Combine(_updates, Version)));
	}

	[Fact]
	public async Task TC_REL_16_ARetryStartsFromAFreshFolder_OldLeftoversAreGone()
	{
		var stale = Path.Combine(_updates, Version, "staging", "old-leftover.txt");
		Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
		File.WriteAllText(stale, "old");
		var zip = ReleaseFixtures.Zip(ReleaseFixtures.ValidEntries);

		var result = await Stager(ReleaseFixtures.Server(Version, zip)).StageAsync(Release, CancellationToken.None);

		Assert.True(result.Succeeded);
		Assert.False(File.Exists(stale));
	}

	[Fact]
	public async Task TC_REL_18_Clear_DeletesTheMarkerAndTheVersionFolder_ButNeverAFolderOutsideTheUpdatesFolder()
	{
		var zip = ReleaseFixtures.Zip(ReleaseFixtures.ValidEntries);
		await Stager(ReleaseFixtures.Server(Version, zip)).StageAsync(Release, CancellationToken.None);
		var marker = Store.Read()!;
		var outside = Path.Combine(Path.GetTempPath(), "tessyn-outside-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(outside, "staging"));
		try
		{
			Store.Clear(marker with { Staging = Path.Combine(outside, "staging") }, deleteVersionFolder: true);
			Assert.True(Directory.Exists(outside));   // refused: not below the updates folder
			Assert.Null(Store.Read());

			Store.Write(marker);
			Store.Clear(marker, deleteVersionFolder: true);
			Assert.False(Directory.Exists(Path.Combine(_updates, Version)));
			Assert.Null(Store.Read());
		}
		finally
		{
			TestDirectory.Delete(outside);
		}
	}

	[Fact]
	public void TC_REL_18_ADamagedMarker_IsDeletedAndReadAsNone()
	{
		Directory.CreateDirectory(_updates);
		File.WriteAllText(Store.MarkerPath, "{ not json");

		Assert.Null(Store.Read());
		Assert.False(File.Exists(Store.MarkerPath));
	}
}
