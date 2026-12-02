using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.WPF.Switch;
using TessynDesktop.WPF.Tests.Fakes;

namespace TessynDesktop.WPF.Tests;

/// <summary>FR.35 / UC.REL.01 / TC.REL: the check of the latest GitHub release (no network: a fake handler answers).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class GitHubReleaseCheckerTests
{
	private static GitHubReleaseChecker Checker(FakeHttpHandler handler) => new(new HttpClient(handler), NullLogger.Instance);

	[Fact]
	public async Task TC_REL_01_ANewRelease_IsFound_WithTheGenericUserAgentAndTheGitHubMediaType()
	{
		var handler = new FakeHttpHandler(_ => ReleaseFixtures.Json(ReleaseFixtures.ReleaseJson("1.2.0.7"), "\"e1\""));

		var result = await Checker(handler).CheckAsync(CancellationToken.None);

		Assert.Equal(ReleaseCheckStatus.Found, result.Status);
		Assert.Equal(new Version(1, 2, 0, 7), result.Release!.Version);
		Assert.Equal("Tessyn-1.2.0.7-win-x64.zip", result.Release.ZipName);
		Assert.EndsWith(".zip.sha256", result.Release.Sha256Url);
		var request = Assert.Single(handler.Requests);
		Assert.Equal("https://api.github.com/repos/vvinogradoff/TessynDesktop/releases/latest", request.RequestUri!.ToString());
		Assert.Equal("Tessyn-Updater", request.Headers.UserAgent.ToString());
		Assert.Equal("application/vnd.github+json", request.Headers.Accept.ToString());
		Assert.False(request.Headers.Contains("If-None-Match"));
	}

	[Fact]
	public async Task TC_REL_02_TheSecondCheck_SendsTheETag_AndA304IsTheSameRelease()
	{
		var calls = 0;
		var handler = new FakeHttpHandler(request => ++calls == 1
			? ReleaseFixtures.Json(ReleaseFixtures.ReleaseJson("1.2.0.7"), "\"e1\"")
			: new HttpResponseMessage(HttpStatusCode.NotModified));
		var checker = Checker(handler);
		await checker.CheckAsync(CancellationToken.None);

		var second = await checker.CheckAsync(CancellationToken.None);

		Assert.Equal(ReleaseCheckStatus.NotModified, second.Status);
		Assert.Equal(new Version(1, 2, 0, 7), second.Release!.Version);
		Assert.Equal("\"e1\"", handler.Requests[1].Headers.GetValues("If-None-Match").Single());
	}

	[Theory]
	[InlineData(HttpStatusCode.InternalServerError)]
	[InlineData(HttpStatusCode.Forbidden)]   // the rate limit
	[InlineData(HttpStatusCode.NotFound)]
	public async Task TC_REL_03_AnErrorAnswer_IsSilent_NoReleaseNoException(HttpStatusCode status)
	{
		var result = await Checker(new FakeHttpHandler(_ => new HttpResponseMessage(status))).CheckAsync(CancellationToken.None);

		Assert.Equal(ReleaseCheckStatus.Failed, result.Status);
		Assert.Null(result.Release);
	}

	[Fact]
	public async Task TC_REL_03_NoNetwork_IsSilent()
	{
		var result = await Checker(new FakeHttpHandler(_ => throw new HttpRequestException("offline"))).CheckAsync(CancellationToken.None);

		Assert.Equal(ReleaseCheckStatus.Failed, result.Status);
	}

	[Fact]
	public async Task TC_REL_03_TheCallersCancellation_IsNotSwallowed()
	{
		using var cancelled = new CancellationTokenSource();
		cancelled.Cancel();
		var handler = new FakeHttpHandler((_, token) => Task.FromCanceled<HttpResponseMessage>(token));

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Checker(handler).CheckAsync(cancelled.Token));
	}

	[Fact]
	public async Task TC_REL_04_AReleaseWithoutItsChecksumAsset_IsUnusable()
	{
		var result = await Checker(new FakeHttpHandler(_ => ReleaseFixtures.Json(ReleaseFixtures.ReleaseJson("1.2.0.7", sha: false)))).CheckAsync(CancellationToken.None);

		Assert.Equal(ReleaseCheckStatus.Unusable, result.Status);
		Assert.Null(result.Release);
	}

	[Fact]
	public async Task TC_REL_04_AReleaseWithoutTheZip_IsUnusable()
	{
		var result = await Checker(new FakeHttpHandler(_ => ReleaseFixtures.Json(ReleaseFixtures.ReleaseJson("1.2.0.7", zip: false)))).CheckAsync(CancellationToken.None);

		Assert.Equal(ReleaseCheckStatus.Unusable, result.Status);
	}

	[Theory]
	[InlineData(true, false, null)]
	[InlineData(false, true, null)]
	[InlineData(false, false, "latest")]
	[InlineData(false, false, "1.2.0.7")]   // no "v" prefix: not one of our tags
	public async Task TC_REL_04_ADraftAPreReleaseOrAnUnversionedTag_IsNotOffered(bool draft, bool prerelease, string? tag)
	{
		var json = ReleaseFixtures.ReleaseJson("1.2.0.7", draft: draft, prerelease: prerelease, tag: tag);

		var result = await Checker(new FakeHttpHandler(_ => ReleaseFixtures.Json(json))).CheckAsync(CancellationToken.None);

		Assert.Equal(ReleaseCheckStatus.Unusable, result.Status);
	}

	[Fact]
	public async Task TC_REL_04_AssetsFromAnotherRepository_AreRefused_TheRepositoryIsPinned()
	{
		var json = ReleaseFixtures.ReleaseJson("1.2.0.7", urlPrefix: "https://github.com/someone-else/Tessyn/releases/download/");

		var result = await Checker(new FakeHttpHandler(_ => ReleaseFixtures.Json(json))).CheckAsync(CancellationToken.None);

		Assert.Equal(ReleaseCheckStatus.Unusable, result.Status);
	}
}
