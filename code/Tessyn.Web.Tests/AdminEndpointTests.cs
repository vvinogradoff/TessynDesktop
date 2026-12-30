using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Tessyn.Web.Accounts;
using Tessyn.Web.Models;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <summary>The administrator's decisions, deleting accounts and link tokens (FR.37.05, 06, 11, 20, 23).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AdminEndpointTests : IAsyncLifetime
{
	private readonly TessynWebFactory _factory = new TessynWebFactory().WithRegistration();
	private MailPickup _mail = null!;
	private HttpClient _admin = null!;

	public async Task InitializeAsync()
	{
		_mail = new MailPickup(_factory.PickupDirectory);
		_admin = await _factory.CreateLoggedInBrowserAsync();
	}

	public async Task DisposeAsync()
	{
		_admin.Dispose();
		await _factory.DisposeAsync();
	}

	private Task<HttpResponseMessage> ActAsync(string id, string action, HttpClient? browser = null)
	{
		return (browser ?? _admin).PostAsync($"/api/admin/accounts/{id}/{action}", null);
	}

	private static Task<bool> DesktopDroppedAsync(FakeDaemon desktop)
	{
		return desktop.Stream.EndsAsync();
	}

	private async Task<HttpStatusCode> DesktopStatusAsync(string token)
	{
		await using var desktop = await FakeDaemon.ConnectAsync(_factory, token);
		return desktop.Stream.Response.StatusCode;
	}

	[Fact]
	public async Task TC_WA_20_the_list_is_newest_first_and_carries_no_secrets()
	{
		var older = _factory.AddAccount("older@example.test", AccountStatus.PendingApproval);
		await Task.Delay(20);
		var newer = _factory.AddAccount("newer@example.test", AccountStatus.Unconfirmed);

		var text = await _admin.GetStringAsync(Constants.Paths.AdminAccounts);
		var list = await _admin.GetFromJsonAsync<AdminAccountList>(Constants.Paths.AdminAccounts, new Link.WireJson().Options);

		Assert.Equal([newer.Id, older.Id, _factory.Administrator.Id], list!.Accounts.Select(a => a.Id));
		Assert.Contains("\"status\":\"pendingApproval\"", text, StringComparison.Ordinal);
		Assert.Contains("\"status\":\"unconfirmed\"", text, StringComparison.Ordinal);
		Assert.DoesNotContain("pbkdf2", text, StringComparison.Ordinal);
		Assert.DoesNotContain("sha256", text, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("epoch", text, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("null", text, StringComparison.Ordinal);
		Assert.True(list.Accounts[2].IsAdmin);
		Assert.NotNull(list.Accounts[2].LastSignInUtc);
	}

	[Theory]
	[InlineData(AccountStatus.PendingApproval, "approve", AccountStatus.Approved)]
	[InlineData(AccountStatus.Rejected, "approve", AccountStatus.Approved)]
	[InlineData(AccountStatus.Suspended, "approve", AccountStatus.Approved)]
	[InlineData(AccountStatus.PendingApproval, "reject", AccountStatus.Rejected)]
	[InlineData(AccountStatus.Approved, "suspend", AccountStatus.Suspended)]
	public async Task TC_WA_20_allowed_changes(AccountStatus from, string action, AccountStatus to)
	{
		var account = _factory.AddAccount("changed@example.test", from);

		var response = await ActAsync(account.Id, action);

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		var body = await response.Content.ReadFromJsonAsync<AdminAccount>(new Link.WireJson().Options);
		Assert.Equal(to, body!.Status);
		Assert.NotNull(body.DecidedUtc);
		Assert.Equal(to, _factory.Accounts.Find(account.Id)!.Status);
	}

	[Theory]
	[InlineData(AccountStatus.Unconfirmed, "approve")]
	[InlineData(AccountStatus.Unconfirmed, "reject")]
	[InlineData(AccountStatus.Unconfirmed, "suspend")]
	[InlineData(AccountStatus.PendingApproval, "suspend")]
	[InlineData(AccountStatus.Approved, "approve")]
	[InlineData(AccountStatus.Approved, "reject")]
	[InlineData(AccountStatus.Rejected, "reject")]
	[InlineData(AccountStatus.Rejected, "suspend")]
	[InlineData(AccountStatus.Suspended, "reject")]
	[InlineData(AccountStatus.Suspended, "suspend")]
	public async Task TC_WA_20_refused_changes(AccountStatus from, string action)
	{
		var account = _factory.AddAccount("kept@example.test", from);

		var response = await ActAsync(account.Id, action);

		await response.AssertErrorAsync(HttpStatusCode.Conflict, "invalidState", "This account has changed in the meantime. Reload the list.");
		Assert.Equal(from, _factory.Accounts.Find(account.Id)!.Status);
	}

	[Theory]
	[InlineData("approve")]
	[InlineData("reject")]
	[InlineData("suspend")]
	[InlineData("delete")]
	public async Task TC_WA_20_an_unknown_id_is_404(string action)
	{
		await (await ActAsync("nobody", action)).AssertErrorAsync(HttpStatusCode.NotFound, "notFound", "There is no such account.");
	}

	[Fact]
	public async Task TC_WA_20_only_an_approval_is_mailed()
	{
		var rejected = _factory.AddAccount("rejected@example.test", AccountStatus.PendingApproval);
		var approved = _factory.AddAccount("approved@example.test", AccountStatus.PendingApproval);

		await ActAsync(rejected.Id, "reject");
		await ActAsync(approved.Id, "approve");
		await _mail.WaitForAsync(approved.Email, Constants.Mail.ApprovedSubject);

		Assert.Empty(_mail.To(rejected.Email));
	}

	[Theory]
	[InlineData("GET", "")]
	[InlineData("POST", "/x/approve")]
	[InlineData("POST", "/x/reject")]
	[InlineData("POST", "/x/suspend")]
	[InlineData("POST", "/x/delete")]
	public async Task TC_WA_21_signed_out_401_not_an_administrator_403(string method, string path)
	{
		var person = _factory.AddAccount("person@example.test");
		using var anonymous = _factory.CreateBrowser();
		using var signedIn = await _factory.CreateLoggedInBrowserAsync(person);
		HttpRequestMessage Request() => new(new HttpMethod(method), Constants.Paths.AdminAccounts + path);

		Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(Request())).StatusCode);
		Assert.Equal(HttpStatusCode.Forbidden, (await signedIn.SendAsync(Request())).StatusCode);
	}

	[Fact]
	public async Task TC_WA_21_an_administrator_who_lost_the_flag_is_403_at_once()
	{
		var second = _factory.AddAccount("second@example.test", isAdmin: true);
		using var browser = await _factory.CreateLoggedInBrowserAsync(second);
		Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(Constants.Paths.AdminAccounts)).StatusCode);

		_factory.Accounts.Update(second.Id, a => a with { IsAdmin = false });

		Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync(Constants.Paths.AdminAccounts)).StatusCode);
	}

	[Fact]
	public async Task TC_WA_22_a_suspension_shuts_the_account_out_and_approving_brings_it_back()
	{
		var account = _factory.AddAccount("suspended@example.test");
		using var browser = await _factory.CreateLoggedInBrowserAsync(account);
		Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsJsonAsync(Constants.Push.SubscribePath,
			new { endpoint = $"https://{TessynWebFactory.PushHost}/one", keys = new { p256dh = "key", auth = "secret" } })).StatusCode);
		await using var events = await SseClient.OpenAsync(browser, Constants.Paths.Events);
		await using var desktop = await FakeDaemon.ConnectAsync(_factory, account.LinkToken);

		Assert.Equal(HttpStatusCode.OK, (await ActAsync(account.Id, "suspend")).StatusCode);

		Assert.True(await events.EndsAsync());
		Assert.True(await DesktopDroppedAsync(desktop));
		Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync(Constants.Paths.Me)).StatusCode);
		Assert.Equal(HttpStatusCode.Unauthorized, await DesktopStatusAsync(account.LinkToken));
		Assert.Empty(_factory.Services.GetRequiredService<Push.PushSubscriptionStore>().GetAll(account.Id));
		await (await browser.LoginAsync(account.Email, account.Password)).AssertErrorAsync(HttpStatusCode.Forbidden, "suspended", Constants.Auth.SuspendedMessage);

		Assert.Equal(HttpStatusCode.OK, (await ActAsync(account.Id, "approve")).StatusCode);

		Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(account.Email, account.Password)).StatusCode);
		Assert.Equal(HttpStatusCode.OK, await DesktopStatusAsync(account.LinkToken));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TC_WA_23_a_deleted_account_is_dead_and_the_address_starts_again_empty(bool byThePerson)
	{
		var account = _factory.AddAccount("leaving@example.test");
		using var browser = await _factory.CreateLoggedInBrowserAsync(account);
		await using var desktop = await FakeDaemon.ConnectAsync(_factory, account.LinkToken);

		var response = byThePerson
			? await browser.PostAsJsonAsync(Constants.Paths.AccountDelete, new DeleteAccountRequest(account.Password))
			: await ActAsync(account.Id, "delete");

		Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
		if (byThePerson)
			Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith(Constants.Auth.CookieName + "=;", StringComparison.Ordinal));
		Assert.True(await DesktopDroppedAsync(desktop));
		Assert.Null(_factory.Accounts.Find(account.Id));
		Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync(Constants.Paths.Me)).StatusCode);
		Assert.Equal(HttpStatusCode.Unauthorized, await DesktopStatusAsync(account.LinkToken));

		var again = await _factory.RegisterAndConfirmAsync(_mail, account.Email);

		Assert.NotEqual(account.Id, again.Id);
		Assert.Equal(AccountStatus.PendingApproval, again.Status);
		Assert.Null(again.LinkTokenSha256);
		Assert.False(again.IsAdmin);
	}

	[Fact]
	public async Task TC_WA_23_deleting_the_own_account_needs_the_password_and_is_throttled()
	{
		var account = _factory.AddAccount("careful@example.test");
		using var browser = await _factory.CreateLoggedInBrowserAsync(account);
		for (var i = 0; i < 5; i++)
			await (await browser.PostAsJsonAsync(Constants.Paths.AccountDelete, new DeleteAccountRequest("wrong")))
				.AssertErrorAsync(HttpStatusCode.Unauthorized, "invalidCredentials", "Invalid email or password");

		var throttled = await browser.PostAsJsonAsync(Constants.Paths.AccountDelete, new DeleteAccountRequest(account.Password));

		Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
		Assert.NotEmpty(throttled.Headers.GetValues("Retry-After"));
		Assert.NotNull(_factory.Accounts.Find(account.Id));
	}

	[Fact]
	public async Task TC_WA_24_an_administrator_cannot_suspend_or_delete_themselves()
	{
		var id = _factory.Administrator.Id;
		var other = _factory.AddAccount("second@example.test", isAdmin: true);

		await (await ActAsync(id, "suspend")).AssertErrorAsync(HttpStatusCode.Conflict, "ownAccount", "You can't do this to this account.");
		await (await ActAsync(id, "delete")).AssertErrorAsync(HttpStatusCode.Conflict, "ownAccount", Constants.Auth.OwnAccountMessage);
		await (await ActAsync(other.Id, "delete")).AssertErrorAsync(HttpStatusCode.Conflict, "ownAccount", Constants.Auth.OwnAccountMessage);
		var own = await _admin.PostAsJsonAsync(Constants.Paths.AccountDelete, new DeleteAccountRequest(TessynWebFactory.Password));
		await own.AssertErrorAsync(HttpStatusCode.Conflict, "adminAccount", "The administrator's account can't be deleted.");
		Assert.Equal(2, _factory.Accounts.GetAll().Count(a => a.IsAdmin));
		Assert.Equal(HttpStatusCode.OK, (await _admin.GetAsync(Constants.Paths.Me)).StatusCode);
	}

	[Fact]
	public async Task TC_WA_25_a_link_token_is_shown_once_and_replaces_the_old_one()
	{
		var account = _factory.AddAccount("tokens@example.test");
		using var browser = await _factory.CreateLoggedInBrowserAsync(account);
		await using var desktop = await FakeDaemon.ConnectAsync(_factory, account.LinkToken);
		var before = await browser.GetFromJsonAsync<AccountDetailsResponse>(Constants.Paths.Account);
		Assert.True(before!.DesktopOnline);

		var response = await browser.PostAsync(Constants.Paths.AccountLinkToken, null);
		var made = await response.Content.ReadFromJsonAsync<LinkTokenResponse>();

		Assert.Equal(TessynWebFactory.PublicBaseUrl, made!.Url);
		Assert.True(await DesktopDroppedAsync(desktop));
		Assert.Equal(HttpStatusCode.Unauthorized, await DesktopStatusAsync(account.LinkToken));
		var after = await browser.GetStringAsync(Constants.Paths.Account);
		Assert.DoesNotContain(made.Token, after, StringComparison.Ordinal);
		Assert.Contains("\"hasLinkToken\":true", after, StringComparison.Ordinal);
		Assert.Contains("linkTokenCreatedUtc", after, StringComparison.Ordinal);
		var file = File.ReadAllText(Path.Combine(Path.GetDirectoryName(_factory.PickupDirectory)!, Constants.Accounts.FileName));
		Assert.DoesNotContain(made.Token, file, StringComparison.Ordinal);
		Assert.Contains(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(made.Token))), file, StringComparison.Ordinal);
		Assert.Equal(HttpStatusCode.OK, await DesktopStatusAsync(made.Token));
	}

	[Fact]
	public async Task TC_WA_25_without_a_configured_address_the_answer_names_the_requests_host()
	{
		using var factory = new TessynWebFactory();
		using var browser = await factory.CreateLoggedInBrowserAsync();

		var made = await (await browser.PostAsync(Constants.Paths.AccountLinkToken, null)).Content.ReadFromJsonAsync<LinkTokenResponse>();

		Assert.Equal("https://localhost", made!.Url);
	}

	[Theory]
	[InlineData("GET", Constants.Paths.Account)]
	[InlineData("POST", Constants.Paths.AccountLinkToken)]
	[InlineData("POST", Constants.Paths.AccountDelete)]
	public async Task The_account_endpoints_need_a_sign_in(string method, string path)
	{
		using var anonymous = _factory.CreateBrowser();

		var request = new HttpRequestMessage(new HttpMethod(method), path);
		if (path == Constants.Paths.AccountDelete)
			request.Content = JsonContent.Create(new DeleteAccountRequest("any"));

		Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(request)).StatusCode);
	}

	[Theory]
	[InlineData(Constants.Paths.Register)]
	[InlineData(Constants.Paths.Forgot)]
	[InlineData(Constants.Paths.SetPassword)]
	[InlineData(Constants.Paths.AccountDelete)]
	[InlineData("/api/admin/accounts/x/approve")]
	public async Task Account_bodies_over_4_KB_are_413(string path)
	{
		var response = await _admin.PostAsJsonAsync(path, new { email = new string('a', 5000) });

		Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
	}
}
