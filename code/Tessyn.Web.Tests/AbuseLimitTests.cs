using System.Net;
using Tessyn.Web.Accounts;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <summary>What one computer on the internet cannot do to other people: keep them out, close the registration, or stop their password mails (FR.38.12).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AbuseLimitTests : IDisposable
{
	private const string Email = "person@example.test";
	private const string Home = "203.0.113.7";
	private const string Stranger = "198.51.100.66";

	private readonly ManualTimeProvider _time = new();
	private readonly TessynWebFactory _factory;
	private readonly MailPickup _mail;

	public AbuseLimitTests()
	{
		_factory = new TessynWebFactory { Time = _time }.WithRegistration();
		_mail = new MailPickup(_factory.PickupDirectory);
	}

	public void Dispose()
	{
		_factory.Dispose();
	}

	private async Task ChooseNewPasswordAsync(HttpClient browser)
	{
		Assert.Equal(HttpStatusCode.Accepted, (await browser.ForgotAsync(Email, Home)).StatusCode);
		var reset = (await _mail.WaitForAsync(Email, Constants.Mail.ResetSubject))[0];
		Assert.Equal(HttpStatusCode.OK, (await browser.SetPasswordAsync(reset.LinkToken, ip: Home)).StatusCode);
	}

	[Fact]
	public async Task TC_WA_14_a_mailed_link_is_the_way_in_while_strangers_use_up_the_limit_of_the_address()
	{
		var person = _factory.AddAccount(Email);
		using var stranger = _factory.CreateBrowser();
		for (var i = 0; i < 20; i++)
			Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.LoginAsync(Email, "wrong password", "198.51.100." + i)).StatusCode);

		using var browser = _factory.CreateBrowser();
		Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.LoginAsync(Email, person.Password, Home)).StatusCode);
		await ChooseNewPasswordAsync(browser);

		Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(Email, ip: Home)).StatusCode);
		// Only the browser that opened the link gets past the limit.
		using var other = _factory.CreateBrowser();
		Assert.Equal(HttpStatusCode.TooManyRequests, (await other.LoginAsync(Email, ip: Home)).StatusCode);
	}

	[Fact]
	public async Task TC_WA_14_after_a_new_password_the_persons_own_wrong_guesses_do_not_count()
	{
		var person = _factory.AddAccount(Email);
		using var browser = _factory.CreateBrowser();
		for (var i = 0; i < 5; i++)
			await browser.LoginAsync(Email, "wrong password", Home);

		Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.LoginAsync(Email, person.Password, Home)).StatusCode);
		await ChooseNewPasswordAsync(browser);

		Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(Email, ip: Home)).StatusCode);
	}

	[Fact]
	public async Task TC_WA_15_one_computer_cannot_use_up_the_registrations_of_the_day()
	{
		using var browser = _factory.CreateBrowser();
		for (var i = 0; i < 10; i++)
		{
			if (i == 5)
				_time.Advance(TimeSpan.FromHours(1));

			Assert.Equal(HttpStatusCode.Accepted, (await browser.RegisterAsync($"nobody{i}@example.test", ip: Stranger)).StatusCode);
		}

		_time.Advance(TimeSpan.FromHours(1));
		var refused = await browser.RegisterAsync("nobody10@example.test", ip: Stranger);

		Assert.Equal(TimeSpan.FromHours(22), refused.Headers.RetryAfter?.Delta);
		await refused.AssertErrorAsync(HttpStatusCode.TooManyRequests, "throttled", Constants.Auth.TooManyAttemptsMessage);
		Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.ForgotAsync(Email, Stranger)).StatusCode);
		Assert.Equal(HttpStatusCode.Accepted, (await browser.RegisterAsync(Email, ip: Home)).StatusCode);
	}

	[Fact]
	public async Task TC_WA_16_password_mails_to_accounts_nobody_approved_do_not_use_up_those_of_approved_people()
	{
		_factory.Set("TessynWeb:Registration:ResetMailsPerDay", "2");
		_factory.AddAccount(Email);
		using var browser = _factory.CreateBrowser();
		for (var i = 0; i < 3; i++)
		{
			_factory.AddAccount($"own{i}@example.test", AccountStatus.PendingApproval);
			await browser.ForgotAsync($"own{i}@example.test", Stranger);
		}

		await browser.ForgotAsync(Email, Home);
		// Requests and mails are worked off in order: once this one is there, the others have been dealt with.
		await _mail.WaitForAsync(Email, Constants.Mail.ResetSubject);

		Assert.Equal(["own0@example.test", "own1@example.test", Email], _mail.All().Select(m => m.To).Order(StringComparer.Ordinal));
	}

	[Fact]
	public async Task TC_WA_16_a_stranger_who_uses_up_the_mails_of_an_address_leaves_its_owner_a_link_that_works()
	{
		_factory.AddAccount(Email);
		_factory.AddAccount("marker@example.test");
		using var browser = _factory.CreateBrowser();
		for (var i = 0; i < 5; i++)
			await browser.ForgotAsync(Email, Stranger);

		await _mail.WaitForAsync(Email, Constants.Mail.ResetSubject, 5);
		_time.Advance(TimeSpan.FromHours(24) - TimeSpan.FromMinutes(1));
		await browser.ForgotAsync(Email, Home);
		await browser.ForgotAsync("marker@example.test", Home);
		await _mail.WaitForAsync("marker@example.test", Constants.Mail.ResetSubject);

		var mails = _mail.To(Email);
		Assert.Equal(5, mails.Count);
		var answers = new List<HttpStatusCode>();
		foreach (var mail in mails)
			answers.Add((await browser.SetPasswordAsync(mail.LinkToken, ip: Home)).StatusCode);

		Assert.Single(answers, HttpStatusCode.OK);
	}
}
