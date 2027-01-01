using System.Net;
using System.Text;
using System.Text.Json;
using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <summary>Two accounts with a desktop each on one server: neither ever sees or reaches anything of the other (FR.38.21).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AccountIsolationTests : IAsyncLifetime
{
	// A clock that stands still makes both relays start their call ids at the same value.
	private readonly TessynWebFactory _factory = new() { Time = new ManualTimeProvider() };
	private TestAccount _alice = null!;
	private TestAccount _bob = null!;
	private HttpClient _aliceBrowser = null!;
	private HttpClient _bobBrowser = null!;

	public async Task InitializeAsync()
	{
		_alice = _factory.AddAccount("alice@example.test");
		_bob = _factory.AddAccount("bob@example.test");
		_aliceBrowser = await _factory.CreateLoggedInBrowserAsync(_alice);
		_bobBrowser = await _factory.CreateLoggedInBrowserAsync(_bob);
	}

	public async Task DisposeAsync()
	{
		_aliceBrowser.Dispose();
		_bobBrowser.Dispose();
		await _factory.DisposeAsync();
	}

	private static async Task<JsonDocument> CallAsync(HttpClient browser, string method = "client.hello")
	{
		var content = new StringContent($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\"}}", Encoding.UTF8, Constants.ContentTypes.Json);
		return JsonDocument.Parse(await (await browser.PostAsync(Constants.Paths.Rpc, content)).Content.ReadAsStringAsync());
	}

	[Fact]
	public async Task TC_WA_30_A_call_reaches_only_the_callers_desktop_and_equal_call_ids_do_not_mix()
	{
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(_factory, _alice.LinkToken);
		await using var bobDesktop = await FakeDaemon.ConnectAsync(_factory, _bob.LinkToken);

		var aliceCall = CallAsync(_aliceBrowser);
		var bobCall = CallAsync(_bobBrowser);
		using var toAlice = await aliceDesktop.ReadRequestAsync();
		using var toBob = await bobDesktop.ReadRequestAsync();
		var id = toAlice.RootElement.GetProperty("id").GetString()!;
		Assert.Equal(id, toBob.RootElement.GetProperty("id").GetString());

		await bobDesktop.ReplyAsync(id, "\"from bob\"");
		using var bobAnswer = await bobCall;
		Assert.False(aliceCall.IsCompleted);
		await aliceDesktop.ReplyAsync(id, "\"from alice\"");
		using var aliceAnswer = await aliceCall;

		Assert.Equal("from bob", bobAnswer.RootElement.GetProperty("result").GetString());
		Assert.Equal("from alice", aliceAnswer.RootElement.GetProperty("result").GetString());
	}

	[Fact]
	public async Task Without_a_desktop_of_its_own_an_account_is_offline_whoever_else_is_connected()
	{
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(_factory, _alice.LinkToken);

		using var answer = await CallAsync(_bobBrowser);

		Assert.Equal(Constants.JsonRpc.DaemonOffline, answer.RootElement.GetProperty("error").GetProperty("code").GetInt32());
	}

	[Fact]
	public async Task TC_WA_31_Events_reach_only_the_browsers_of_the_same_account()
	{
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(_factory, _alice.LinkToken);
		await using var bobDesktop = await FakeDaemon.ConnectAsync(_factory, _bob.LinkToken);
		await using var aliceEvents = await SseClient.OpenAsync(_aliceBrowser, Constants.Paths.Events);
		await using var bobEvents = await SseClient.OpenAsync(_bobBrowser, Constants.Paths.Events);
		await aliceEvents.NextDataAsync();
		await bobEvents.NextDataAsync();

		await aliceDesktop.PostEventsAsync("[{\"method\":\"tree.changed\",\"params\":{\"of\":\"alice\"}}]");
		await bobDesktop.PostEventsAsync("[{\"method\":\"tree.changed\",\"params\":{\"of\":\"bob\"}}]");

		Assert.Contains("alice", (await aliceEvents.NextDataAsync()).Data, StringComparison.Ordinal);
		Assert.Contains("bob", (await bobEvents.NextDataAsync()).Data, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Signing_out_ends_the_sign_ins_and_streams_of_that_account_only()
	{
		await using var aliceEvents = await SseClient.OpenAsync(_aliceBrowser, Constants.Paths.Events);
		await using var bobEvents = await SseClient.OpenAsync(_bobBrowser, Constants.Paths.Events);
		await aliceEvents.NextDataAsync();
		await bobEvents.NextDataAsync();

		await _aliceBrowser.PostAsync(Constants.Paths.Logout, null);

		await Assert.ThrowsAnyAsync<Exception>(() => aliceEvents.NextDataAsync(TimeSpan.FromSeconds(5)));
		Assert.Equal(HttpStatusCode.OK, (await _bobBrowser.GetAsync(Constants.Paths.Me)).StatusCode);
		_factory.RuntimeOf(_bob.Id).Hub.PublishJson("still.here", "{}");
		Assert.Contains("still.here", (await bobEvents.NextDataAsync()).Data, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(AccountStatus.PendingApproval, HttpStatusCode.Forbidden, Constants.ErrorCodes.NotApproved)]
	[InlineData(AccountStatus.Rejected, HttpStatusCode.Forbidden, Constants.ErrorCodes.NotApproved)]
	[InlineData(AccountStatus.Suspended, HttpStatusCode.Forbidden, Constants.ErrorCodes.Suspended)]
	[InlineData(AccountStatus.Unconfirmed, HttpStatusCode.Unauthorized, Constants.ErrorCodes.InvalidCredentials)]
	public async Task Only_an_approved_account_signs_in_or_connects_a_desktop(AccountStatus status, HttpStatusCode expected, string code)
	{
		var carol = _factory.AddAccount("carol@example.test", status);
		using var browser = _factory.CreateBrowser();

		var login = await browser.PostAsJsonAsync(Constants.Paths.Login, new Models.LoginRequest(carol.Email, carol.Password));
		using var desktop = _factory.CreateDaemonHttp();
		desktop.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", carol.LinkToken);
		var link = await desktop.GetAsync(Constants.Paths.LinkStream, HttpCompletionOption.ResponseHeadersRead);

		Assert.Equal(expected, login.StatusCode);
		Assert.Equal(code, (await login.Content.ReadFromJsonAsync<Models.ErrorResponse>())!.Code);
		Assert.False(login.Headers.Contains("Set-Cookie"));
		Assert.Equal(HttpStatusCode.Unauthorized, link.StatusCode);
	}
}
