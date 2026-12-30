using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <summary>The limits for people (FR.37.12, contract section 5).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AccountLimitTests
{
	private const string Wrong = "wrong password";

	private static string Ip(int host)
	{
		return "198.51.100." + host;
	}

	private static void AssertThrottled(HttpResponseMessage response)
	{
		Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
		Assert.True(int.Parse(response.Headers.GetValues("Retry-After").Single()) > 0);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task TC_WA_08_20_failures_of_one_address_from_anywhere_known_or_not(bool known)
	{
		using var factory = new TessynWebFactory();
		var email = known ? factory.AddAccount("target@example.test").Email : "nobody@example.test";
		using var browser = factory.CreateBrowser();
		for (var i = 0; i < 20; i++)
			Assert.Equal(HttpStatusCode.Unauthorized, (await browser.LoginAsync(email, Wrong, Ip(i))).StatusCode);

		var throttled = await browser.LoginAsync(email.ToUpperInvariant(), Wrong, Ip(100));

		AssertThrottled(throttled);
		Assert.Equal("throttled", await throttled.CodeAsync());
		Assert.Equal(HttpStatusCode.Unauthorized, (await browser.LoginAsync("someone.else@example.test", Wrong, Ip(100))).StatusCode);
	}

	[Fact]
	public void TC_WA_08_the_default_limits()
	{
		var throttle = new Options.ThrottleOptions();
		var registration = new Options.RegistrationOptions();

		Assert.Equal((5, 15d, 20, 60d, 300, 60d), (throttle.PerIpFailures, throttle.PerIpWindowMinutes, throttle.AddressFailures,
			throttle.AddressWindowMinutes, throttle.GlobalFailures, throttle.GlobalWindowMinutes));
		Assert.Equal((5, 60d, 20, 60d, 2, 5d), (throttle.MailRequestsPerIp, throttle.MailRequestWindowMinutes, throttle.SetPasswordPerIp,
			throttle.SetPasswordWindowMinutes, throttle.ConcurrentPasswordChecks, throttle.PasswordCheckWaitSeconds));
		Assert.Equal((5, 50, 50, 500), (registration.MailsPerAddressPerDay, registration.RegistrationMailsPerDay,
			registration.ResetMailsPerDay, registration.MaxUnconfirmedAccounts));
	}

	[Fact]
	public async Task TC_WA_08_overall_failures_stop_everyone_but_a_trusted_device()
	{
		using var factory = new TessynWebFactory().Set("TessynWeb:Auth:Throttle:GlobalFailures", "3");
		var owner = factory.AddAccount("owner@example.test");
		using var trusted = await factory.CreateLoggedInBrowserAsync(owner);
		using var stranger = factory.CreateBrowser();
		for (var i = 0; i < 3; i++)
			await stranger.LoginAsync($"guess{i}@example.test", Wrong, Ip(i));

		AssertThrottled(await stranger.LoginAsync(owner.Email, owner.Password, Ip(50)));
		Assert.Equal(HttpStatusCode.OK, (await trusted.LoginAsync(owner.Email, owner.Password, Ip(51))).StatusCode);
	}

	[Fact]
	public async Task TC_WA_08_a_trusted_device_is_exempt_from_the_address_limit_only_for_its_own_account()
	{
		using var factory = new TessynWebFactory().Set("TessynWeb:Auth:Throttle:AddressFailures", "2");
		var owner = factory.AddAccount("owner@example.test");
		var other = factory.AddAccount("other@example.test");
		using var trusted = await factory.CreateLoggedInBrowserAsync(owner);
		using var stranger = factory.CreateBrowser();
		for (var i = 0; i < 2; i++)
		{
			await stranger.LoginAsync(owner.Email, Wrong, Ip(i));
			await stranger.LoginAsync(other.Email, Wrong, Ip(i + 10));
		}

		AssertThrottled(await stranger.LoginAsync(owner.Email, owner.Password, Ip(50)));
		Assert.Equal(HttpStatusCode.OK, (await trusted.LoginAsync(owner.Email, owner.Password, Ip(51))).StatusCode);
		AssertThrottled(await trusted.LoginAsync(other.Email, other.Password, Ip(52)));
	}

	[Fact]
	public async Task TC_WA_08_parallel_guesses_at_one_address_from_many_ips_are_capped()
	{
		using var factory = new TessynWebFactory()
			.Set("TessynWeb:Auth:Throttle:AddressFailures", "4")
			.Set("TessynWeb:Auth:Throttle:PasswordCheckWaitSeconds", "60");
		var target = factory.AddAccount("target@example.test");
		using var browser = factory.CreateBrowser();

		var answers = await Task.WhenAll(Enumerable.Range(0, 30).Select(i => Task.Run(() => browser.LoginAsync(target.Email, Wrong, Ip(i)))));

		Assert.Equal(4, answers.Count(a => a.StatusCode == HttpStatusCode.Unauthorized));
		Assert.Equal(26, answers.Count(a => a.StatusCode == HttpStatusCode.TooManyRequests));
	}

	[Fact]
	public async Task TC_WA_08_only_so_many_passwords_are_checked_at_once()
	{
		using var factory = new TessynWebFactory().Set("TessynWeb:Auth:Throttle:PasswordCheckWaitSeconds", "0.05");
		var account = factory.AddAccount("busy@example.test");
		using var browser = factory.CreateBrowser();
		var gate = factory.Services.GetRequiredService<PasswordGate>();
		var first = await gate.TryEnterAsync(CancellationToken.None);
		var second = await gate.TryEnterAsync(CancellationToken.None);
		Assert.NotNull(first);
		Assert.NotNull(second);

		var refused = await browser.LoginAsync(account.Email, account.Password);

		Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
		Assert.Equal("5", refused.Headers.GetValues("Retry-After").Single());
		first.Dispose();
		Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(account.Email, account.Password)).StatusCode);
		second.Dispose();
	}

	[Fact]
	public async Task TC_WA_08_registrations_and_password_requests_of_one_ip_are_counted_together()
	{
		var time = new ManualTimeProvider();
		using var factory = new TessynWebFactory { Time = time }.WithRegistration();
		using var browser = factory.CreateBrowser();
		for (var i = 0; i < 3; i++)
			Assert.Equal(HttpStatusCode.Accepted, (await browser.RegisterAsync($"r{i}@example.test", ip: Ip(1))).StatusCode);
		for (var i = 0; i < 2; i++)
			Assert.Equal(HttpStatusCode.Accepted, (await browser.ForgotAsync($"f{i}@example.test", Ip(1))).StatusCode);

		var throttled = await browser.ForgotAsync("f9@example.test", Ip(1));

		AssertThrottled(throttled);
		await throttled.AssertErrorAsync(HttpStatusCode.TooManyRequests, "throttled", "Too many attempts. Try again later.");
		AssertThrottled(await browser.RegisterAsync("r9@example.test", ip: Ip(1)));
		Assert.Equal(HttpStatusCode.Accepted, (await browser.ForgotAsync("f9@example.test", Ip(2))).StatusCode);
		time.Advance(TimeSpan.FromMinutes(60));
		Assert.Equal(HttpStatusCode.Accepted, (await browser.ForgotAsync("f9@example.test", Ip(1))).StatusCode);
	}

	[Fact]
	public async Task TC_WA_08_password_links_are_tried_20_times_per_ip()
	{
		using var factory = new TessynWebFactory();
		using var browser = factory.CreateBrowser();
		for (var i = 0; i < 20; i++)
			Assert.Equal(HttpStatusCode.Gone, (await browser.SetPasswordAsync("guess" + i, ip: Ip(1))).StatusCode);

		AssertThrottled(await browser.SetPasswordAsync("guess", ip: Ip(1)));
		Assert.Equal(HttpStatusCode.Gone, (await browser.SetPasswordAsync("guess", ip: Ip(2))).StatusCode);
	}

	[Fact]
	public async Task TC_WA_08_one_address_is_sent_5_mails_a_day_and_the_last_link_keeps_working()
	{
		using var factory = new TessynWebFactory().WithRegistration();
		var mail = new MailPickup(factory.PickupDirectory);
		using var browser = factory.CreateBrowser();
		for (var i = 0; i < 7; i++)
			Assert.Equal(HttpStatusCode.Accepted, (await browser.RegisterAsync("often@example.test", ip: Ip(i))).StatusCode);
		await browser.RegisterAsync("last@example.test", ip: Ip(20));
		await mail.WaitForAsync("last@example.test", Constants.Mail.ConfirmSubject);

		var sent = mail.To("often@example.test");

		Assert.Equal(5, sent.Count);
		var stored = factory.Accounts.FindByEmail(EmailAddress.TryParse("often@example.test")!)!.MailTokenSha256;
		var tokens = factory.Services.GetRequiredService<SecretTokens>();
		Assert.Single(sent, m => tokens.HashOf(m.LinkToken) == stored);
	}

	[Fact]
	public async Task TC_WA_08_beyond_the_daily_registration_mails_registering_answers_busy()
	{
		using var factory = new TessynWebFactory().WithRegistration().Set("TessynWeb:Registration:RegistrationMailsPerDay", "2");
		var account = factory.AddAccount("known@example.test");
		using var browser = factory.CreateBrowser();
		await browser.RegisterAsync("one@example.test", ip: Ip(1));
		await browser.RegisterAsync("two@example.test", ip: Ip(2));

		var unknown = await browser.RegisterAsync("three@example.test", ip: Ip(3));
		var known = await browser.RegisterAsync(account.Email, ip: Ip(4));

		await unknown.AssertErrorAsync(HttpStatusCode.ServiceUnavailable, "busy", "This isn't possible right now. Try again later.");
		Assert.Equal(HttpStatusCode.ServiceUnavailable, known.StatusCode);
		Assert.Equal(HttpStatusCode.Accepted, (await browser.ForgotAsync(account.Email, Ip(5))).StatusCode);
	}

	[Fact]
	public async Task TC_WA_08_beyond_the_daily_password_mails_they_are_dropped_silently()
	{
		using var factory = new TessynWebFactory().WithRegistration().Set("TessynWeb:Registration:ResetMailsPerDay", "1");
		var mail = new MailPickup(factory.PickupDirectory);
		var first = factory.AddAccount("first@example.test");
		var second = factory.AddAccount("second@example.test");
		using var browser = factory.CreateBrowser();

		Assert.Equal(HttpStatusCode.Accepted, (await browser.ForgotAsync(first.Email, Ip(1))).StatusCode);
		Assert.Equal(HttpStatusCode.Accepted, (await browser.ForgotAsync(second.Email, Ip(2))).StatusCode);
		await browser.RegisterAsync("marker@example.test", ip: Ip(3));
		await mail.WaitForAsync("marker@example.test", Constants.Mail.ConfirmSubject);

		Assert.Single(mail.To(first.Email));
		Assert.Empty(mail.To(second.Email));
		Assert.Null(factory.Accounts.Find(second.Id)!.MailTokenSha256);
	}

	[Fact]
	public async Task TC_WA_08_no_more_accounts_than_the_limit_wait_for_confirmation()
	{
		using var factory = new TessynWebFactory().WithRegistration().Set("TessynWeb:Registration:MaxUnconfirmedAccounts", "1");
		var mail = new MailPickup(factory.PickupDirectory);
		var known = factory.AddAccount("known@example.test");
		using var browser = factory.CreateBrowser();
		await browser.RegisterAsync("one@example.test", ip: Ip(1));
		await browser.RegisterAsync("two@example.test", ip: Ip(2));
		await browser.RegisterAsync(known.Email, ip: Ip(3));
		await mail.WaitForAsync(known.Email, Constants.Mail.AlreadyRegisteredSubject);

		Assert.Empty(mail.To("two@example.test"));
		Assert.Null(factory.Accounts.FindByEmail(EmailAddress.TryParse("two@example.test")!));
	}

	[Fact]
	public async Task TC_WA_09_signing_in_to_ones_own_account_forgets_nothing_about_other_addresses()
	{
		using var factory = new TessynWebFactory();
		var own = factory.AddAccount("own@example.test");
		var victim = factory.AddAccount("victim@example.test");
		using var browser = factory.CreateBrowser();
		for (var i = 0; i < 2; i++)
			await browser.LoginAsync(own.Email, Wrong, Ip(1));
		for (var i = 0; i < 3; i++)
			await browser.LoginAsync(victim.Email, Wrong, Ip(1));

		// Five failures from this IP: even the right password has to wait.
		AssertThrottled(await browser.LoginAsync(own.Email, own.Password, Ip(1)));
		Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(own.Email, own.Password, Ip(2))).StatusCode);
	}

	[Fact]
	public async Task TC_WA_09_a_success_frees_only_the_failures_for_that_address()
	{
		using var factory = new TessynWebFactory();
		var own = factory.AddAccount("own@example.test");
		var victim = factory.AddAccount("victim@example.test");
		using var browser = factory.CreateBrowser();
		for (var i = 0; i < 3; i++)
			await browser.LoginAsync(victim.Email, Wrong, Ip(1));
		await browser.LoginAsync(own.Email, Wrong, Ip(1));
		Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(own.Email, own.Password, Ip(1))).StatusCode);

		// The three guesses at the victim still count: two more are allowed, not five.
		for (var i = 0; i < 2; i++)
			Assert.Equal(HttpStatusCode.Unauthorized, (await browser.LoginAsync(victim.Email, Wrong, Ip(1))).StatusCode);
		AssertThrottled(await browser.LoginAsync(victim.Email, Wrong, Ip(1)));
	}
}
