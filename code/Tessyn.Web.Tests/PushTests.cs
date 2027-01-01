using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Tessyn.Web.Models;
using Tessyn.Web.Push;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <remarks>Created by Claude</remarks>
public sealed class PushTests
{
	private const string Endpoint = "https://push.example.test/send/abc123";

	private static object Subscription(string endpoint = Endpoint) => new { endpoint, keys = new { p256dh = "BPublicKeyValue", auth = "authSecret" } };

	private static string Posted(string kind, string itemId = "A1", string title = "Pick one", string nodeId = "n1", string session = "Build", bool? desktopAway = null) =>
		$"[{{\"method\":\"attention.posted\",\"params\":{{\"nodeId\":\"{nodeId}\",\"sessionName\":\"{session}\",\"itemId\":\"{itemId}\",\"number\":1,\"kind\":\"{kind}\",\"title\":\"{title}\""
		+ (desktopAway is { } away ? $",\"desktopAway\":{(away ? "true" : "false")}" : string.Empty) + "}}]";

	private static async Task<(TessynWebFactory Factory, FakePushSender Sender, HttpClient Browser)> StartAsync(Action<TessynWebFactory>? configure = null)
	{
		var sender = new FakePushSender();
		var factory = new TessynWebFactory { PushSender = sender };
		configure?.Invoke(factory);
		var browser = await factory.CreateLoggedInBrowserAsync();
		return (factory, sender, browser);
	}

	[Fact]
	public async Task The_push_endpoints_need_a_login()
	{
		using var factory = new TessynWebFactory { PushSender = new FakePushSender() };
		using var browser = factory.CreateBrowser();

		var key = await browser.GetAsync(Constants.Push.KeyPath);
		var subscribe = await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription());
		var unsubscribe = await browser.PostAsJsonAsync(Constants.Push.UnsubscribePath, new { endpoint = Endpoint });

		Assert.Equal(HttpStatusCode.Unauthorized, key.StatusCode);
		Assert.Equal(HttpStatusCode.Unauthorized, subscribe.StatusCode);
		Assert.Equal(HttpStatusCode.Unauthorized, unsubscribe.StatusCode);
	}

	[Fact]
	public async Task Subscribe_and_unsubscribe_need_the_client_header()
	{
		var (factory, _, browser) = await StartAsync();
		using (factory)
		using (browser)
		{
			browser.DefaultRequestHeaders.Remove(TessynWebFactory.ClientHeader);

			var subscribe = await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription());
			var unsubscribe = await browser.PostAsJsonAsync(Constants.Push.UnsubscribePath, new { endpoint = Endpoint });

			Assert.Equal(HttpStatusCode.BadRequest, subscribe.StatusCode);
			Assert.Equal(HttpStatusCode.BadRequest, unsubscribe.StatusCode);
		}
	}

	[Fact]
	public async Task The_public_key_is_stable_across_restarts()
	{
		var (first, _, browser) = await StartAsync();
		string key;
		using (first)
		using (browser)
		{
			var response = await browser.GetFromJsonAsync<PushKeyResponse>(Constants.Push.KeyPath);
			key = response!.PublicKey;
			Assert.False(string.IsNullOrWhiteSpace(key));
			Assert.True(File.Exists(first.Services.GetRequiredService<Tessyn.Web.Hosting.StateDirectory>().FileFor(Constants.Push.VapidFileName)));

			using var second = new TessynWebFactory { PushSender = new FakePushSender() }.SharingStateWith(first);
			using var secondBrowser = await second.CreateLoggedInBrowserAsync();
			var again = await secondBrowser.GetFromJsonAsync<PushKeyResponse>(Constants.Push.KeyPath);

			Assert.Equal(key, again!.PublicKey);
		}
	}

	[Theory]
	[InlineData("http://push.example.test/x")]
	[InlineData("not a url")]
	[InlineData("")]
	public async Task A_subscription_with_a_bad_endpoint_is_refused(string endpoint)
	{
		var (factory, _, browser) = await StartAsync();
		using (factory)
		using (browser)
		{
			var response = await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription(endpoint));

			Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		}
	}

	[Fact]
	public async Task A_subscription_without_keys_is_refused()
	{
		var (factory, _, browser) = await StartAsync();
		using (factory)
		using (browser)
		{
			var response = await browser.PostAsJsonAsync(Constants.Push.SubscribePath, new { endpoint = Endpoint });

			Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		}
	}

	[Fact]
	public async Task An_oversized_subscription_body_is_413()
	{
		var (factory, _, browser) = await StartAsync();
		using (factory)
		using (browser)
		{
			var response = await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription(Endpoint + new string('x', Constants.Push.SubscriptionBodyBytes)));

			Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
		}
	}

	[Fact]
	public async Task A_posted_ask_is_pushed_to_every_subscription()
	{
		var (factory, sender, browser) = await StartAsync();
		using (factory)
		using (browser)
		{
			Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription())).StatusCode);
			Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription("https://push.example.test/send/second"))).StatusCode);
			await using var daemon = await FakeDaemon.ConnectAsync(factory);

			var post = await daemon.PostEventsAsync(Posted("ask"));
			var sent = await sender.WaitForAsync(2);

			Assert.Equal(HttpStatusCode.NoContent, post.StatusCode);
			Assert.Equal(2, sent.Count);
			var message = sent[0].Message;
			Assert.Equal("ASK · Build", message.Title);
			Assert.Equal("Pick one", message.Body);
			Assert.Equal("n1/A1", message.Tag);
			Assert.Equal("n1", message.NodeId);
			Assert.Equal("A1", message.ItemId);
			Assert.True(message.IsUrgent);
			Assert.Equal([Endpoint, "https://push.example.test/send/second"], sent.Select(s => s.Subscription.Endpoint).Order());
		}
	}

	[Theory]
	[InlineData("critical", true)]
	[InlineData("ask", true)]
	[InlineData("alert", false)]
	[InlineData("todo", false)]
	public async Task Critical_alert_ask_and_todo_push_and_only_critical_and_ask_are_urgent(string kind, bool urgent)
	{
		var (factory, sender, browser) = await StartAsync();
		using (factory)
		using (browser)
		{
			await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription());
			await using var daemon = await FakeDaemon.ConnectAsync(factory);

			await daemon.PostEventsAsync(Posted(kind));
			var sent = await sender.WaitForAsync(1);

			Assert.Equal(urgent, Assert.Single(sent).Message.IsUrgent);
		}
	}

	[Fact]
	public async Task An_item_posted_while_the_desktop_is_away_pushes()
	{
		var (factory, sender, browser) = await StartAsync();
		using (factory)
		using (browser)
		{
			await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription());
			await using var daemon = await FakeDaemon.ConnectAsync(factory);

			await daemon.PostEventsAsync(Posted("ask", desktopAway: true));
			var sent = await sender.WaitForAsync(1);

			Assert.Equal("A1", Assert.Single(sent).Message.ItemId);
		}
	}

	[Fact]
	public async Task An_item_posted_while_the_desktop_is_present_does_not_push_and_a_later_away_item_does()
	{
		var (factory, sender, browser) = await StartAsync();
		using (factory)
		using (browser)
		{
			await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription());
			await using var daemon = await FakeDaemon.ConnectAsync(factory);

			await daemon.PostEventsAsync(Posted("critical", itemId: "A1", desktopAway: false));
			await daemon.PostEventsAsync(Posted("ask", itemId: "A2", desktopAway: true));
			var sent = await sender.WaitForAsync(2, TimeSpan.FromSeconds(1));

			Assert.Equal("A2", Assert.Single(sent).Message.ItemId);
		}
	}

	[Fact]
	public async Task An_item_without_the_desktop_stamp_of_an_older_daemon_pushes_as_before()
	{
		var (factory, sender, browser) = await StartAsync();
		using (factory)
		using (browser)
		{
			await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription());
			await using var daemon = await FakeDaemon.ConnectAsync(factory);

			await daemon.PostEventsAsync(Posted("ask"));
			var sent = await sender.WaitForAsync(1);

			Assert.Equal("A1", Assert.Single(sent).Message.ItemId);
		}
	}

	[Fact]
	public async Task A_decided_item_and_other_events_do_not_push()
	{
		var (factory, sender, browser) = await StartAsync();
		using (factory)
		using (browser)
		{
			await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription());
			await using var daemon = await FakeDaemon.ConnectAsync(factory);

			await daemon.PostEventsAsync(Posted("decided"));
			await daemon.PostEventsAsync("[{\"method\":\"attention.changed\",\"params\":{\"nodeId\":\"n1\"}}]");
			await daemon.PostEventsAsync(Posted("ask", itemId: "A2"));
			var sent = await sender.WaitForAsync(2, TimeSpan.FromSeconds(1));

			Assert.Equal("A2", Assert.Single(sent).Message.ItemId);
		}
	}

	[Fact]
	public async Task A_gone_subscription_is_dropped_and_a_removed_one_gets_nothing()
	{
		var (factory, sender, browser) = await StartAsync();
		using (factory)
		using (browser)
		{
			sender.Outcome = PushSendOutcome.Expired;
			await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription());
			await using var daemon = await FakeDaemon.ConnectAsync(factory);

			await daemon.PostEventsAsync(Posted("ask", itemId: "A1"));
			await sender.WaitForAsync(1);
			await WaitUntilAsync(() => factory.Services.GetRequiredService<PushSubscriptionStore>().GetAll(factory.Administrator.Id).Count == 0);
			await daemon.PostEventsAsync(Posted("ask", itemId: "A2"));
			var sent = await sender.WaitForAsync(2, TimeSpan.FromSeconds(1));

			Assert.Single(sent);
		}
	}

	[Fact]
	public async Task Unsubscribe_stops_the_pushes()
	{
		var (factory, sender, browser) = await StartAsync();
		using (factory)
		using (browser)
		{
			await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription());
			var unsubscribe = await browser.PostAsJsonAsync(Constants.Push.UnsubscribePath, new { endpoint = Endpoint });
			await using var daemon = await FakeDaemon.ConnectAsync(factory);

			await daemon.PostEventsAsync(Posted("ask"));
			var sent = await sender.WaitForAsync(1, TimeSpan.FromSeconds(1));

			Assert.Equal(HttpStatusCode.NoContent, unsubscribe.StatusCode);
			Assert.Empty(sent);
		}
	}

	[Fact]
	public async Task Subscriptions_survive_a_restart()
	{
		var (first, _, browser) = await StartAsync();
		using (first)
		using (browser)
		{
			await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription());

			var secondSender = new FakePushSender();
			using var second = new TessynWebFactory { PushSender = secondSender }.SharingStateWith(first);
			using var secondBrowser = await second.CreateLoggedInBrowserAsync();
			await using var daemon = await FakeDaemon.ConnectAsync(second);

			await daemon.PostEventsAsync(Posted("ask"));
			var sent = await secondSender.WaitForAsync(1);

			Assert.Equal(Endpoint, Assert.Single(sent).Subscription.Endpoint);
		}
	}

	[Fact]
	public async Task TC_WA_40_A_phone_that_subscribed_before_there_were_accounts_belongs_to_the_administrator()
	{
		var sender = new FakePushSender();
		using var factory = new TessynWebFactory { PushSender = sender };
		var state = Directory.CreateDirectory(Path.GetDirectoryName(factory.PickupDirectory)!).FullName;
		await File.WriteAllTextAsync(
			Path.Combine(state, Constants.Push.SubscriptionsFileName),
			$$"""[{"endpoint":"{{Endpoint}}","p256dh":"BPublicKeyValue","auth":"authSecret","createdUtc":"2026-11-26T09:26:00+00:00"}]""");

		await using var daemon = await FakeDaemon.ConnectAsync(factory);
		await daemon.PostEventsAsync(Posted("ask"));
		var sent = await sender.WaitForAsync(1);

		var phone = Assert.Single(sent).Subscription;
		Assert.Equal(Endpoint, phone.Endpoint);
		Assert.Equal(factory.Administrator.Id, phone.AccountId);
	}

	[Fact]
	public async Task A_failing_push_service_does_not_disturb_the_relay()
	{
		var (factory, sender, browser) = await StartAsync();
		using (factory)
		using (browser)
		{
			sender.Throws = true;
			await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription());
			await using var daemon = await FakeDaemon.ConnectAsync(factory);

			var post = await daemon.PostEventsAsync(Posted("ask"));
			await sender.WaitForAsync(1);
			var next = await daemon.PostEventsAsync(Posted("ask", itemId: "A2"));

			Assert.Equal(HttpStatusCode.NoContent, post.StatusCode);
			Assert.Equal(HttpStatusCode.NoContent, next.StatusCode);
		}
	}

	[Fact]
	public async Task A_burst_over_the_limit_is_merged_into_one_notification()
	{
		var (factory, sender, browser) = await StartAsync(f =>
		{
			f.Set("TessynWeb:Push:BurstMaxIndividual", "2");
			f.Set("TessynWeb:Push:BurstWindowSeconds", "0.6");
		});
		using (factory)
		using (browser)
		{
			await browser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription());
			await using var daemon = await FakeDaemon.ConnectAsync(factory);

			for (var i = 1; i <= 5; i++)
				await daemon.PostEventsAsync(Posted("ask", itemId: "A" + i));
			var sent = await sender.WaitForAsync(3);

			Assert.Equal(3, sent.Count);
			Assert.Equal(["A1", "A2"], sent.Where(s => s.Message.ItemId is not null).Select(s => s.Message.ItemId).Order());
			var merged = sent.Single(s => s.Message.ItemId is null).Message;
			Assert.Equal("3 new Focus items", merged.Body);
			Assert.Null(merged.NodeId);
		}
	}

	[Fact]
	public void The_topic_is_32_url_safe_characters_and_stable_per_tag()
	{
		var topic = WebPushSender.TopicFor("n1/A1");

		Assert.Equal(Constants.Push.TopicLength, topic.Length);
		Assert.Equal(topic, WebPushSender.TopicFor("n1/A1"));
		Assert.NotEqual(topic, WebPushSender.TopicFor("n1/A2"));
	}

	private static async Task WaitUntilAsync(Func<bool> condition)
	{
		var until = DateTime.UtcNow + TimeSpan.FromSeconds(5);
		while (!condition() && DateTime.UtcNow < until)
			await Task.Delay(20);
	}
}
