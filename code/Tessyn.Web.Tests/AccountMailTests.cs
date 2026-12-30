using System.Net;
using Tessyn.Web.Accounts;
using Tessyn.Web.Models;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <summary>The administrator's notice, retries, logs, links and the purge (FR.37.04, FR.37.42).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AccountMailTests
{
	private const string Email = "new.person@example.test";

	private static async Task<string> RegisterAsync(HttpClient browser, RecordingMailSender sender, string email = Email, string name = "New Person")
	{
		var before = sender.Sent.Count;
		Assert.Equal(HttpStatusCode.Accepted, (await browser.RegisterAsync(email, name)).StatusCode);
		await Site.UntilAsync(() => sender.Sent.Count > before, "the confirm mail");
		var body = sender.Sent[before].Body;
		var start = body.IndexOf("/#/set-password/", StringComparison.Ordinal) + "/#/set-password/".Length;
		return body[start..body.IndexOf('\r', start)];
	}

	[Fact]
	public async Task TC_WA_10_the_notice_names_the_person_and_is_sent_again_after_a_restart_but_not_twice()
	{
		var refusing = new RecordingMailSender();
		using var first = new TessynWebFactory { MailSender = refusing }.WithRegistration();
		using var browser = first.CreateBrowser();
		var token = await RegisterAsync(browser, refusing, name: "Pat Example");
		refusing.Failures = int.MaxValue;
		Assert.Equal(HttpStatusCode.OK, (await browser.SetPasswordAsync(token)).StatusCode);
		await Site.UntilAsync(() => refusing.Attempts.Any(m => m.To == TessynWebFactory.AdminMailbox), "a try at the notice");
		var account = first.Accounts.FindByEmail(EmailAddress.TryParse(Email)!)!;
		Assert.Null(account.AdminNotifiedUtc);

		var working = new RecordingMailSender();
		using var second = new TessynWebFactory { MailSender = working }.WithRegistration().SharingStateWith(first);
		await Site.UntilAsync(() => second.Accounts.Find(account.Id)!.AdminNotifiedUtc is not null, "the notice after the restart");

		var notice = Assert.Single(working.Sent);
		Assert.Equal(TessynWebFactory.AdminMailbox, notice.To);
		Assert.Equal("New Tessyn Web registration: " + Email, notice.Subject);
		var expected = string.Join("\r\n",
			"A new person registered for Tessyn Web and confirmed their email address.",
			"",
			"Name:  Pat Example",
			"Email: " + Email,
			$"Registered: {account.CreatedUtc.UtcDateTime:yyyy-MM-dd HH:mm} UTC",
			"",
			"Approve or reject: https://tessyn.example/#/admin");
		Assert.Equal(expected, notice.Body);

		var again = new RecordingMailSender();
		using var third = new TessynWebFactory { MailSender = again }.WithRegistration().SharingStateWith(first);
		using var other = third.CreateBrowser();
		await RegisterAsync(other, again, "marker@example.test");
		Assert.DoesNotContain(again.Sent, m => m.To == TessynWebFactory.AdminMailbox);
	}

	[Fact]
	public async Task TC_WA_11_a_failed_mail_is_tried_again_after_1_5_and_30_minutes_and_nothing_personal_is_logged()
	{
		var time = new SteppedTimeProvider();
		var sender = new RecordingMailSender { Failures = int.MaxValue };
		var logs = new RecordingLoggerProvider();
		using var factory = new TessynWebFactory { Time = time, MailSender = sender, Logs = logs }.WithRegistration();
		using var browser = factory.CreateBrowser();

		var response = await browser.RegisterAsync(Email, "Zzyzx Unmistakable");

		Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
		var attempts = 1;
		foreach (var minutes in new[] { 1, 5, 30 })
		{
			var delay = TimeSpan.FromMinutes(minutes);
			await Site.UntilAsync(() => sender.Attempts.Count == attempts && time.HasTimer(delay), $"the wait of {minutes} minutes");
			time.Advance(delay - TimeSpan.FromSeconds(1));
			Assert.Equal(attempts, sender.Attempts.Count);
			time.Advance(TimeSpan.FromSeconds(1));
			attempts++;
		}

		await Site.UntilAsync(() => logs.Lines.Any(l => l.StartsWith("Giving up", StringComparison.Ordinal)), "giving up");
		Assert.Equal(4, sender.Attempts.Count);
		var account = factory.Accounts.FindByEmail(EmailAddress.TryParse(Email)!)!;
		Assert.Contains(logs.Lines, l => l.StartsWith("Giving up on a Confirm mail for account " + account.Id, StringComparison.Ordinal));
		var link = sender.Attempts[0].Body;
		var token = link[(link.IndexOf("set-password/", StringComparison.Ordinal) + "set-password/".Length)..].Split('\r')[0];
		var everything = string.Join('\n', logs.Lines);
		foreach (var secret in new[] { Email, "Zzyzx", token, "set-password/", "someone (hopefully you)" })
			Assert.DoesNotContain(secret, everything, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public async Task TC_WA_11_a_mail_that_failed_once_arrives_at_the_retry()
	{
		var time = new SteppedTimeProvider();
		var sender = new RecordingMailSender { Failures = 1 };
		using var factory = new TessynWebFactory { Time = time, MailSender = sender }.WithRegistration();
		using var browser = factory.CreateBrowser();

		await browser.RegisterAsync(Email);
		await Site.UntilAsync(() => time.HasTimer(TimeSpan.FromMinutes(1)), "the wait");
		time.Advance(TimeSpan.FromMinutes(1));

		await Site.UntilAsync(() => sender.Sent.Count == 1, "the retry");
		Assert.Equal(Email, sender.Sent[0].To);
	}

	[Fact]
	public async Task TC_WA_12_links_use_the_configured_address_whatever_the_Host_header_says()
	{
		using var factory = new TessynWebFactory().WithRegistration();
		var mail = new MailPickup(factory.PickupDirectory);
		using var browser = factory.CreateBrowser();
		var request = new HttpRequestMessage(HttpMethod.Post, Constants.Paths.Register)
		{
			Content = System.Net.Http.Json.JsonContent.Create(new RegisterRequest(Email, "New Person")),
		};
		request.Headers.Host = "attacker.example.test";

		Assert.Equal(HttpStatusCode.Accepted, (await browser.SendAsync(request)).StatusCode);
		var confirm = (await mail.WaitForAsync(Email, Constants.Mail.ConfirmSubject))[0];

		Assert.Contains("https://tessyn.example/#/set-password/", confirm.Body, StringComparison.Ordinal);
		Assert.DoesNotContain("attacker", confirm.Body, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Every_mail_has_an_id_of_its_own_and_asks_robots_not_to_answer()
	{
		using var factory = new TessynWebFactory().WithRegistration();
		var mail = new MailPickup(factory.PickupDirectory);
		using var browser = factory.CreateBrowser();

		await browser.RegisterAsync(Email);
		await browser.RegisterAsync(Email);
		var mails = await mail.WaitForAsync(Email, Constants.Mail.ConfirmSubject, 2);

		Assert.All(mails, m => Assert.Matches("^<[0-9a-f]{32}@example\\.test>$", m.Headers["Message-ID"]));
		Assert.All(mails, m => Assert.Equal("auto-generated", m.Headers["Auto-Submitted"]));
		Assert.NotEqual(mails[0].Headers["Message-ID"], mails[1].Headers["Message-ID"]);
	}

	[Fact]
	public async Task TC_WA_13_expired_unconfirmed_accounts_are_removed_every_hour()
	{
		var time = new SteppedTimeProvider();
		var sender = new RecordingMailSender();
		using var factory = new TessynWebFactory { Time = time, MailSender = sender }.WithRegistration();
		var approved = factory.AddAccount("approved@example.test");
		using var browser = factory.CreateBrowser();
		await RegisterAsync(browser, sender, "old@example.test");
		time.Advance(TimeSpan.FromHours(23));
		await RegisterAsync(browser, sender, "young@example.test");
		var emails = () => factory.Accounts.GetAll().Select(a => a.Email).ToList();
		Assert.Contains("old@example.test", emails());

		await Site.UntilAsync(() => time.HasTimer(TimeSpan.FromHours(1)), "the purge to wait");
		time.Advance(TimeSpan.FromHours(1));

		await Site.UntilAsync(() => !emails().Contains("old@example.test"), "the purge");
		Assert.Contains("young@example.test", emails());
		Assert.Contains(approved.Email, emails());
	}

	[Fact]
	public async Task TC_WA_13_expired_unconfirmed_accounts_are_removed_at_the_start()
	{
		var sender = new RecordingMailSender();
		using var first = new TessynWebFactory { MailSender = sender }.WithRegistration();
		using var browser = first.CreateBrowser();
		await RegisterAsync(browser, sender);
		var time = new ManualTimeProvider();
		time.Advance(TimeSpan.FromHours(25));

		using var restarted = new TessynWebFactory { Time = time }.SharingStateWith(first);

		await Site.UntilAsync(() => restarted.Accounts.GetAll().All(a => a.IsAdmin), "the purge at the start");
	}
}
