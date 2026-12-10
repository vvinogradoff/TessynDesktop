using System.Net;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <remarks>Created by Claude</remarks>
public sealed class GoEndpointTests
{
	private static string Go(string url, string extra = "") => $"{Constants.Paths.Go}?u={Uri.EscapeDataString(url)}{extra}";

	[Fact]
	public async Task Go_requires_the_auth_cookie()
	{
		using var factory = new TessynWebFactory();
		using var client = factory.CreateBrowser();
		var response = await client.GetAsync(Go("https://github.com/o/r/pull/1"));
		Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
	}

	[Fact]
	public async Task Go_redirects_an_https_target_without_caching()
	{
		using var factory = new TessynWebFactory();
		using var login = await factory.CreateLoggedInBrowserAsync();
		var cookie = string.Join("; ", (await login.GetAsync(Constants.Paths.Me)).RequestMessage!.Headers.GetValues("Cookie"));
		using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
		client.DefaultRequestHeaders.Add("Cookie", cookie);
		var response = await client.GetAsync(Go("https://github.com/o/r/pull/1?x=1&y=2"));
		Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
		Assert.Equal("https://github.com/o/r/pull/1?x=1&y=2", response.Headers.Location!.ToString());
		Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
	}

	[Fact]
	public async Task Go_page_mode_returns_a_meta_refresh_with_the_encoded_url()
	{
		using var factory = new TessynWebFactory();
		using var client = await factory.CreateLoggedInBrowserAsync();
		var response = await client.GetAsync(Go("https://github.com/o/r/pull/1?x=1&y=2", "&m=page"));
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		var body = await response.Content.ReadAsStringAsync();
		Assert.Contains("http-equiv=\"refresh\"", body);
		Assert.Contains("url=https://github.com/o/r/pull/1?x=1&amp;y=2", body);
	}

	[Theory]
	[InlineData("http://github.com/x")]
	[InlineData("javascript:alert(1)")]
	[InlineData("//github.com/x")]
	[InlineData("/relative")]
	[InlineData("https://user:pw@github.com/x")]
	[InlineData("not a url")]
	[InlineData("")]
	public async Task Go_rejects_anything_but_an_absolute_https_url(string target)
	{
		using var factory = new TessynWebFactory();
		using var client = await factory.CreateLoggedInBrowserAsync();
		var response = await client.GetAsync(Go(target));
		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
	}
}
