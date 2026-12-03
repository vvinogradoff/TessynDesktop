using Microsoft.Web.WebView2.Core;
using TessynDesktop.WPF.Infrastructure;

namespace TessynDesktop.WPF.Tests;

/// <summary>FR.35: a missing WebView2 runtime is detected, not crashed on.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class WebViewRuntimeCheckTests
{
	[Fact]
	public void IsInstalled_True_WhenAVersionIsReported()
		=> Assert.True(new WebViewRuntimeCheck(() => "120.0.2210.91").IsInstalled());

	[Fact]
	public void IsInstalled_False_WhenTheRuntimeIsNotFound()
		=> Assert.False(new WebViewRuntimeCheck(() => throw new WebView2RuntimeNotFoundException(new Exception("missing"))).IsInstalled());

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	public void IsInstalled_False_WhenNoVersionIsReported(string? version)
		=> Assert.False(new WebViewRuntimeCheck(() => version).IsInstalled());

	[Fact]
	public void DownloadUrl_IsTheOfficialPage()
		=> Assert.Equal("https://developer.microsoft.com/microsoft-edge/webview2/", Constants.WebViewRuntime.DownloadUrl);
}
