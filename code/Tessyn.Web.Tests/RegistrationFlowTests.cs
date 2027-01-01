using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Tessyn.Web.Accounts;
using Tessyn.Web.Models;
using Tessyn.Web.Push;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <summary>Registration, confirmation, approval and forgotten passwords (FR.38.01 to 09).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class RegistrationFlowTests : IDisposable
{
	private const string Email = "new.person@example.test";

	private readonly ManualTimeProvider _time = new();
	private readonly TessynWebFactory _factory;
	private readonly MailPickup _mail;

	public RegistrationFlowTests()
	{
		_factory = new TessynWebFactory { Time = _time }.WithRegistration();
		_mail = new MailPickup(_factory.PickupDirectory);
	}

	public void Dispose()
	{
		_factory.Dispose();
	}

	private Account? Find(string email)
	{
		return _factory.Accounts.FindByEmail(EmailAddress.TryParse(email)!);
	}

	[Fact]
	public async Task TC_WA_01_register_confirm_approve_and_sign_in()
	{
		using var browser = _factory.CreateBrowser();

		var registered = await browser.RegisterAsync(Email, "Pat Example");
		Assert.Equal(HttpStatusCode.Accepted, registered.StatusCode);
		Assert.Equal(new StatusResponse("sent"), await registered.Content.ReadFromJsonAsync<StatusResponse>());

		var confirm = (await _mail.WaitForAsync(Email, "Confirm your email for Tessyn Web"))[0];
		Assert.Contains($"{TessynWebFactory.PublicBaseUrl}/#/set-password/{confirm.LinkToken}", confirm.Body, StringComparison.Ordinal);
		Assert.Contains("within 24 hours", confirm.Body, StringComparison.Ordinal);
		Assert.Equal("auto-generated", confirm.Headers["Auto-Submitted"]);
		Assert.Equal("All", confirm.Headers["X-Auto-Response-Suppress"]);
		Assert.Contains("text/plain", confirm.Headers["Content-Type"], StringComparison.OrdinalIgnoreCase);
		Assert.Equal(AccountStatus.Unconfirmed, Find(Email)!.Status);

		var set = await browser.SetPasswordAsync(confirm.LinkToken);
		Assert.Equal(new StatusResponse("pending"), await set.Content.ReadFromJsonAsync<StatusResponse>());
		await (await browser.LoginAsync(Email)).AssertErrorAsync(HttpStatusCode.Forbidden, "notApproved", Constants.Auth.NotApprovedMessage);

		var notice = (await _mail.WaitForAsync(TessynWebFactory.AdminMailbox, "New Tessyn Web registration: " + Email))[0];
		Assert.Contains("Name:  Pat Example", notice.Body, StringComparison.Ordinal);
		Assert.Contains($"{TessynWebFactory.PublicBaseUrl}/#/admin", notice.Body, StringComparison.Ordinal);

		using var admin = await _factory.CreateLoggedInBrowserAsync();
		var approved = await admin.PostAsync($"/api/admin/accounts/{Find(Email)!.Id}/approve", null);
		Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
		var ready = (await _mail.WaitForAsync(Email, "Your Tessyn Web account is ready"))[0];
		Assert.Contains($"Sign in: {TessynWebFactory.PublicBaseUrl}/#/login", ready.Body, StringComparison.Ordinal);

		var login = await browser.LoginAsync(Email);
		Assert.Equal(new AccountResponse(Email, "Pat Example", false, false), await login.Content.ReadFromJsonAsync<AccountResponse>());
		Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(Constants.Paths.Me)).StatusCode);
	}

	[Theory]
	[InlineData(Constants.Paths.Register)]
	[InlineData(Constants.Paths.Forgot)]
	public async Task TC_WA_02_every_kind_of_address_gets_the_same_answer_and_its_own_mail(string path)
	{
		var states = new Dictionary<string, AccountStatus?>
		{
			["new@example.test"] = null,
			["unconfirmed@example.test"] = AccountStatus.Unconfirmed,
			["pending@example.test"] = AccountStatus.PendingApproval,
			["rejected@example.test"] = AccountStatus.Rejected,
			["approved@example.test"] = AccountStatus.Approved,
			["suspended@example.test"] = AccountStatus.Suspended,
		};
		using var browser = _factory.CreateBrowser();
		foreach (var (email, status) in states)
		{
			if (status == AccountStatus.Unconfirmed)
			{
				await browser.RegisterAsync(email, ip: "203.0.113.1");
				await _mail.WaitForAsync(email, Constants.Mail.ConfirmSubject);
			}
			else if (status is { } known)
			{
				_factory.AddAccount(email, known);
			}
		}

		var answers = new List<string>();
		var host = 10;
		foreach (var email in states.Keys)
		{
			var request = path == Constants.Paths.Register
				? browser.RegisterAsync(email, ip: "203.0.113." + host++)
				: browser.ForgotAsync(email, ip: "203.0.113." + host++);
			var response = await request;
			var headers = response.Headers.Concat(response.Content.Headers)
				.Where(h => h.Key != "Date")
				.Select(h => $"{h.Key}={string.Join(",", h.Value)}")
				.Order();
			answers.Add($"{(int)response.StatusCode} {string.Join(";", headers)} {Convert.ToHexString(await response.Content.ReadAsByteArrayAsync())}");
		}

		Assert.Single(answers.Distinct());
		Assert.StartsWith("202 ", answers[0], StringComparison.Ordinal);
		if (path == Constants.Paths.Register)
		{
			await _mail.WaitForAsync("new@example.test", Constants.Mail.ConfirmSubject);
			await _mail.WaitForAsync("unconfirmed@example.test", Constants.Mail.ConfirmSubject, 2);
			await _mail.WaitForAsync("pending@example.test", Constants.Mail.WaitingSubject);
			await _mail.WaitForAsync("rejected@example.test", Constants.Mail.WaitingSubject);
			await _mail.WaitForAsync("approved@example.test", Constants.Mail.AlreadyRegisteredSubject);
			await _mail.WaitForAsync("suspended@example.test", Constants.Mail.AlreadyRegisteredSubject);
			return;
		}

		await _mail.WaitForAsync("unconfirmed@example.test", Constants.Mail.ConfirmSubject, 2);
		foreach (var email in new[] { "pending@example.test", "rejected@example.test", "approved@example.test", "suspended@example.test" })
			await _mail.WaitForAsync(email, Constants.Mail.ResetSubject);

		Assert.Empty(_mail.To("new@example.test"));
		Assert.Null(Find("new@example.test"));
	}

	[Theory]
	[InlineData("not an address", "Name", "invalidEmail")]
	[InlineData("a@b.test\r\nBcc: x@y.test", "Name", "invalidEmail")]
	[InlineData(null, "Name", "invalidEmail")]
	[InlineData(Email, null, "invalidName")]
	[InlineData(Email, "   ", "invalidName")]
	[InlineData(Email, "Two\nLines", "invalidName")]
	[InlineData(Email, "Tab\there", "invalidName")]
	[InlineData(Email, "Nul\0", "invalidName")]
	[InlineData(Email, "Separated\u2028name", "invalidName")]
	[InlineData(Email, "123456789012345678901234567890123456789012345678901234567890123456789012345678901", "invalidName")]
	public async Task TC_WA_03_form_errors(string? email, string? name, string code)
	{
		using var browser = _factory.CreateBrowser();

		var response = await browser.PostAsJsonAsync(Constants.Paths.Register, new RegisterRequest(email, name));

		var message = code == "invalidEmail" ? "Enter a valid email address." : "Enter your name (up to 80 characters).";
		await response.AssertErrorAsync(HttpStatusCode.BadRequest, code, message);
	}

	[Fact]
	public async Task TC_WA_03_a_long_name_is_accepted_and_never_mailed_to_the_unconfirmed_address()
	{
		const string name = "Zzyzx Unmistakable";
		using var browser = _factory.CreateBrowser();

		Assert.Equal(HttpStatusCode.Accepted, (await browser.RegisterAsync("long@example.test", new string('n', 80))).StatusCode);
		Assert.Equal(HttpStatusCode.Accepted, (await browser.RegisterAsync(Email, "  " + name + "  ")).StatusCode);
		var confirm = (await _mail.WaitForAsync(Email, Constants.Mail.ConfirmSubject))[0];

		Assert.DoesNotContain(name, confirm.Body + confirm.Subject + string.Join(' ', confirm.Headers.Values), StringComparison.Ordinal);
		Assert.Equal(name, Find(Email)!.Name);
	}

	[Fact]
	public async Task TC_WA_03_closed_registration_is_refused_and_the_rest_keeps_working()
	{
		using var factory = new TessynWebFactory().WithRegistration().Set("TessynWeb:Registration:Enabled", "false");
		var mail = new MailPickup(factory.PickupDirectory);
		factory.AddAccount("known@example.test");
		using var browser = factory.CreateBrowser();

		await (await browser.RegisterAsync(Email)).AssertErrorAsync(HttpStatusCode.Forbidden, "registrationClosed", "Registration is closed at the moment.");
		Assert.Equal(HttpStatusCode.Accepted, (await browser.ForgotAsync("known@example.test")).StatusCode);

		await mail.WaitForAsync("known@example.test", Constants.Mail.ResetSubject);
		var site = await browser.GetFromJsonAsync<SiteResponse>(Constants.Paths.Site);
		Assert.False(site!.RegistrationOpen);
	}

	[Fact]
	public async Task Without_registration_settings_the_server_starts_and_a_password_request_changes_nothing()
	{
		using var factory = new TessynWebFactory();
		using var browser = factory.CreateBrowser();

		Assert.Equal(HttpStatusCode.Forbidden, (await browser.RegisterAsync(Email)).StatusCode);
		Assert.Equal(HttpStatusCode.Accepted, (await browser.ForgotAsync(TessynWebFactory.Email)).StatusCode);
		var site = await browser.GetStringAsync(Constants.Paths.Site);

		Assert.Equal("{\"registrationOpen\":false,\"publicUrl\":\"https://localhost\"}", site);
		Assert.Null(factory.Administrator.MailTokenSha256);
	}

	[Fact]
	public async Task The_site_names_the_operator_and_the_contact_when_configured()
	{
		using var factory = new TessynWebFactory().WithRegistration()
			.Set("TessynWeb:Registration:OperatorName", "Example Operator")
			.Set("TessynWeb:Registration:ContactEmail", "help@example.test");
		var mail = new MailPickup(factory.PickupDirectory);
		using var browser = factory.CreateBrowser();

		var site = await browser.GetFromJsonAsync<SiteResponse>(Constants.Paths.Site);
		await browser.RegisterAsync(Email);

		Assert.Equal(new SiteResponse(true, TessynWebFactory.PublicBaseUrl, "Example Operator", "help@example.test"), site);
		var confirm = (await mail.WaitForAsync(Email, Constants.Mail.ConfirmSubject))[0];
		Assert.EndsWith("Tessyn\n\nQuestions: help@example.test", confirm.Body, StringComparison.Ordinal);
	}

	[Fact]
	public async Task TC_WA_04_a_confirm_link_works_once()
	{
		using var browser = _factory.CreateBrowser();
		await browser.RegisterAsync(Email);
		var token = (await _mail.WaitForAsync(Email, Constants.Mail.ConfirmSubject))[0].LinkToken;

		// Opening the link only loads the page: the token is in the fragment and no request carries it.
		await browser.GetAsync("/");
		Assert.Equal(AccountStatus.Unconfirmed, Find(Email)!.Status);

		Assert.Equal(HttpStatusCode.OK, (await browser.SetPasswordAsync(token)).StatusCode);
		await (await browser.SetPasswordAsync(token, "another long password"))
			.AssertErrorAsync(HttpStatusCode.Gone, "linkExpired", "This link is no longer valid. Ask for a new one.");
		await (await browser.SetPasswordAsync("never-issued")).AssertErrorAsync(HttpStatusCode.Gone, "linkExpired", Constants.Auth.LinkExpiredMessage);
		await (await browser.SetPasswordAsync(string.Empty)).AssertErrorAsync(HttpStatusCode.Gone, "linkExpired", Constants.Auth.LinkExpiredMessage);
	}

	[Theory]
	[InlineData(23, HttpStatusCode.OK)]
	[InlineData(24, HttpStatusCode.Gone)]
	public async Task TC_WA_04_a_confirm_link_lasts_24_hours(int hours, HttpStatusCode expected)
	{
		using var browser = _factory.CreateBrowser();
		await browser.RegisterAsync(Email);
		var token = (await _mail.WaitForAsync(Email, Constants.Mail.ConfirmSubject))[0].LinkToken;

		_time.Advance(TimeSpan.FromHours(hours));

		Assert.Equal(expected, (await browser.SetPasswordAsync(token)).StatusCode);
	}

	[Fact]
	public async Task TC_WA_04_a_newer_link_replaces_the_old_one_and_takes_the_new_name()
	{
		using var browser = _factory.CreateBrowser();
		await browser.RegisterAsync(Email, "First");
		var first = (await _mail.WaitForAsync(Email, Constants.Mail.ConfirmSubject))[0].LinkToken;
		await browser.RegisterAsync(Email, "Second");
		var second = (await _mail.WaitForAsync(Email, Constants.Mail.ConfirmSubject, 2)).Select(m => m.LinkToken).Single(t => t != first);

		Assert.Equal(HttpStatusCode.Gone, (await browser.SetPasswordAsync(first)).StatusCode);
		Assert.Equal(HttpStatusCode.OK, (await browser.SetPasswordAsync(second)).StatusCode);
		Assert.Equal("Second", Find(Email)!.Name);
	}

	[Fact]
	public async Task TC_WA_04_of_parallel_uses_exactly_one_wins()
	{
		using var factory = new TessynWebFactory().WithRegistration().Set("TessynWeb:Auth:Throttle:ConcurrentPasswordChecks", "8");
		var mail = new MailPickup(factory.PickupDirectory);
		using var browser = factory.CreateBrowser();
		await browser.RegisterAsync(Email);
		var token = (await mail.WaitForAsync(Email, Constants.Mail.ConfirmSubject))[0].LinkToken;

		var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() => browser.SetPasswordAsync(token, "parallel password " + i))));

		var winner = Array.FindIndex(answers, a => a.StatusCode == HttpStatusCode.OK);
		Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.OK));
		Assert.Equal(7, answers.Count(a => a.StatusCode == HttpStatusCode.Gone));
		await (await browser.LoginAsync(Email, "parallel password " + winner)).AssertErrorAsync(HttpStatusCode.Forbidden, "notApproved", Constants.Auth.NotApprovedMessage);
	}

	[Theory]
	[InlineData("elevenchars")]
	[InlineData("")]
	[InlineData(Email)]
	[InlineData("NEW.PERSON@EXAMPLE.TEST")]
	[InlineData(null)]
	public async Task TC_WA_05_a_weak_password_leaves_the_link_usable(string? password)
	{
		using var browser = _factory.CreateBrowser();
		await browser.RegisterAsync(Email);
		var token = (await _mail.WaitForAsync(Email, Constants.Mail.ConfirmSubject))[0].LinkToken;

		var refused = await browser.SetPasswordAsync(token, password ?? new string('p', 1025));

		await refused.AssertErrorAsync(HttpStatusCode.BadRequest, "weakPassword", "Use at least 12 characters, and not your email address.");
		Assert.Equal(HttpStatusCode.OK, (await browser.SetPasswordAsync(token, "twelve chars")).StatusCode);
	}

	[Fact]
	public async Task TC_WA_06_a_reset_signs_out_everywhere_and_says_so_by_mail()
	{
		var account = _factory.AddAccount(Email);
		using var signedIn = await _factory.CreateLoggedInBrowserAsync(account);
		Assert.Equal(HttpStatusCode.NoContent, (await signedIn.PostAsJsonAsync(Constants.Push.SubscribePath,
			new { endpoint = $"https://{TessynWebFactory.PushHost}/one", keys = new { p256dh = "key", auth = "secret" } })).StatusCode);
		var subscriptions = _factory.Services.GetRequiredService<PushSubscriptionStore>();
		Assert.Single(subscriptions.GetAll(account.Id));
		await using var events = await SseClient.OpenAsync(signedIn, Constants.Paths.Events);

		using var browser = _factory.CreateBrowser();
		Assert.Equal(HttpStatusCode.Accepted, (await browser.ForgotAsync(Email)).StatusCode);
		var reset = (await _mail.WaitForAsync(Email, "Choose a new password for Tessyn Web"))[0];
		Assert.Contains("within 24 hours", reset.Body, StringComparison.Ordinal);

		// Asking changes nothing: the old password and the open sign-in still work.
		using (var other = _factory.CreateBrowser())
			Assert.Equal(HttpStatusCode.OK, (await other.LoginAsync(Email, account.Password)).StatusCode);
		Assert.Equal(HttpStatusCode.OK, (await signedIn.GetAsync(Constants.Paths.Me)).StatusCode);

		var set = await browser.SetPasswordAsync(reset.LinkToken);

		Assert.Equal(new StatusResponse("approved"), await set.Content.ReadFromJsonAsync<StatusResponse>());
		Assert.True(await events.EndsAsync());
		Assert.Equal(HttpStatusCode.Unauthorized, (await signedIn.GetAsync(Constants.Paths.Me)).StatusCode);
		Assert.Empty(subscriptions.GetAll(account.Id));
		var changed = (await _mail.WaitForAsync(Email, "Your Tessyn Web password was changed"))[0];
		Assert.Contains($"make a new desktop link token as well: {TessynWebFactory.PublicBaseUrl}/#/account", changed.Body, StringComparison.Ordinal);
		Assert.Equal(HttpStatusCode.Unauthorized, (await browser.LoginAsync(Email, account.Password)).StatusCode);
		Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(Email)).StatusCode);
		Assert.Equal(HttpStatusCode.Gone, (await browser.SetPasswordAsync(reset.LinkToken)).StatusCode);
	}

	[Theory]
	[InlineData(23, HttpStatusCode.OK)]
	[InlineData(24, HttpStatusCode.Gone)]
	public async Task TC_WA_06_a_reset_link_lasts_24_hours(int hours, HttpStatusCode expected)
	{
		_factory.AddAccount(Email);
		using var browser = _factory.CreateBrowser();
		await browser.ForgotAsync(Email);
		var token = (await _mail.WaitForAsync(Email, Constants.Mail.ResetSubject))[0].LinkToken;

		_time.Advance(TimeSpan.FromHours(hours));

		Assert.Equal(expected, (await browser.SetPasswordAsync(token)).StatusCode);
	}

	[Fact]
	public async Task TC_WA_06_an_unknown_address_gets_nothing()
	{
		_factory.AddAccount("known@example.test");
		using var browser = _factory.CreateBrowser();

		await browser.ForgotAsync("unknown@example.test");
		await browser.ForgotAsync("known@example.test");
		// Jobs and mails are worked off in order: once the second mail is there, the first request has been dealt with.
		await _mail.WaitForAsync("known@example.test", Constants.Mail.ResetSubject);

		Assert.Single(_mail.All());
		Assert.Null(Find("unknown@example.test"));
	}

	[Fact]
	public async Task TC_WA_07_pending_and_rejected_look_the_same_suspended_does_not()
	{
		var pending = _factory.AddAccount("pending@example.test", AccountStatus.PendingApproval);
		var rejected = _factory.AddAccount("rejected@example.test", AccountStatus.Rejected);
		var suspended = _factory.AddAccount("suspended@example.test", AccountStatus.Suspended);
		using var browser = _factory.CreateBrowser();

		var first = await browser.LoginAsync(pending.Email, pending.Password);
		var second = await browser.LoginAsync(rejected.Email, rejected.Password);
		var third = await browser.LoginAsync(suspended.Email, suspended.Password);

		Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
		Assert.Equal(first.StatusCode, second.StatusCode);
		await second.AssertErrorAsync(HttpStatusCode.Forbidden, "notApproved", "Your account isn't approved yet. You'll get an email when it is.");
		await third.AssertErrorAsync(HttpStatusCode.Forbidden, "suspended", "This account is suspended.");
		foreach (var account in new[] { pending, rejected, suspended })
			await (await browser.LoginAsync(account.Email, "wrong password", "198.51.100.7"))
				.AssertErrorAsync(HttpStatusCode.Unauthorized, "invalidCredentials", "Invalid email or password");

		await browser.RegisterAsync(pending.Email);
		await browser.RegisterAsync(rejected.Email);
		var waiting = (await _mail.WaitForAsync(pending.Email, Constants.Mail.WaitingSubject))[0];
		Assert.Equal(waiting.Body, (await _mail.WaitForAsync(rejected.Email, Constants.Mail.WaitingSubject))[0].Body);
	}
}
