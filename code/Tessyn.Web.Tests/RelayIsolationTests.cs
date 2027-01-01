using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Tessyn.Web.Accounts;
using Tessyn.Web.Link;
using Tessyn.Web.Push;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <summary>Nothing of one account can be read, claimed or triggered by another (FR.38.21).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class RelayIsolationTests
{
	private static object Subscription(string endpoint) => new { endpoint, keys = new { p256dh = "BPublicKeyValue", auth = "authSecret" } };

	private static string Ask(string title) =>
		$"[{{\"method\":\"attention.posted\",\"params\":{{\"nodeId\":\"n1\",\"itemId\":\"A1\",\"kind\":\"ask\",\"title\":\"{title}\"}}}}]";

	[Fact]
	public async Task TC_WA_31_The_desktop_status_and_a_borrowed_Last_Event_ID_never_show_the_other_accounts_events()
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var bobEvents = await TwoAccounts.EventsAsync(two.BobBrowser);
		await using var aliceEvents = await TwoAccounts.EventsAsync(two.AliceBrowser);
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		var status = await aliceEvents.NextDataAsync();
		await aliceDesktop.PostEventsAsync("[{\"method\":\"tree.changed\",\"params\":{\"of\":\"alice-secret\"}}]");
		var secret = await aliceEvents.NextDataAsync();

		// Bob's next frame is his own marker: alice's link.status and event did not come before it.
		two.Factory.RuntimeOf(two.Bob.Id).Hub.PublishJson("bob.marker", "{}");
		Assert.Contains("bob.marker", (await bobEvents.NextDataAsync()).Data, StringComparison.Ordinal);

		foreach (var borrowed in new[] { status.Id!, secret.Id! })
		{
			await using var resumed = await TwoAccounts.EventsAsync(two.BobBrowser, borrowed);
			two.Factory.RuntimeOf(two.Bob.Id).Hub.PublishJson("bob.next", "{}");
			var frame = await resumed.NextDataAsync();
			while (!frame.Data!.Contains("bob.next", StringComparison.Ordinal))
			{
				Assert.DoesNotContain("alice", frame.Data, StringComparison.Ordinal);
				frame = await resumed.NextDataAsync();
			}
		}
	}

	[Fact]
	public async Task TC_WA_32_A_request_of_the_other_account_is_unknown_and_equal_request_ids_do_not_mix()
	{
		await using var two = await TwoAccounts.StartAsync(new TessynWebFactory { Time = new ManualTimeProvider() });
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		using var accepted = await TwoAccounts.RpcAsync(two.AliceBrowser, "session.send", "same-id");
		using var toAlice = await aliceDesktop.ReadRequestAsync();

		Assert.Equal(HttpStatusCode.NotFound, (await two.BobBrowser.GetAsync("/api/requests/same-id")).StatusCode);

		await using var bobDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Bob.LinkToken);
		using var bobAccepted = await TwoAccounts.RpcAsync(two.BobBrowser, "session.send", "same-id");
		using var toBob = await bobDesktop.ReadRequestAsync();

		Assert.Equal(toAlice.RootElement.GetProperty("id").GetString(), toBob.RootElement.GetProperty("id").GetString());

		// Alice's desktop answers bob's call id as well: it means nothing in his relay.
		await aliceDesktop.ReplyAsync(toBob.RootElement.GetProperty("id").GetString()!, "\"of-alice\"");
		await aliceDesktop.ReplyAsync(toAlice.RootElement.GetProperty("id").GetString()!, "\"of-alice\"");
		var bobState = await two.BobBrowser.GetStringAsync("/api/requests/same-id");
		Assert.DoesNotContain("of-alice", bobState, StringComparison.Ordinal);
		Assert.DoesNotContain("\"done\"", bobState, StringComparison.Ordinal);
	}

	[Fact]
	public async Task TC_WA_33_A_blob_of_the_other_account_is_not_found_and_its_owner_can_still_claim_it()
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		await using var bobDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Bob.LinkToken);
		var upload = two.AliceBrowser.PostAsync(Constants.Paths.Attachments, TwoAccounts.Upload(100));
		using var fetch = await aliceDesktop.ReadRequestAsync();
		var path = "/link/blob/" + fetch.RootElement.GetProperty("params").GetProperty("blobId").GetString();

		using var foreign = await bobDesktop.GetAsync(path, two.Bob.LinkToken);
		using var unknown = await bobDesktop.GetAsync("/link/blob/" + new string('a', 32), two.Bob.LinkToken);
		using var own = await aliceDesktop.GetAsync(path, two.Alice.LinkToken);

		Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
		Assert.Equal(unknown.StatusCode, foreign.StatusCode);
		Assert.Equal(await unknown.Content.ReadAsStringAsync(), await foreign.Content.ReadAsStringAsync());
		Assert.Equal(HttpStatusCode.OK, own.StatusCode);
		Assert.Equal(100, (await own.Content.ReadAsByteArrayAsync()).Length);
		await aliceDesktop.ReplyAsync(fetch.RootElement.GetProperty("id").GetString()!, "{}");
		Assert.Equal(HttpStatusCode.OK, (await upload).StatusCode);
	}

	[Fact]
	public async Task TC_WA_34_Notifications_go_to_the_own_account_and_an_address_moves_with_the_last_subscriber()
	{
		var sender = new FakePushSender();
		await using var two = await TwoAccounts.StartAsync(new TessynWebFactory { PushSender = sender });
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		await using var bobDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Bob.LinkToken);
		const string aliceOnly = "https://push.example.test/alice";
		const string shared = "https://push.example.test/shared";
		var store = two.Factory.Services.GetRequiredService<PushSubscriptionStore>();
		await two.AliceBrowser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription(aliceOnly));
		await two.AliceBrowser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription(shared));

		// Bob can't take away what is alice's.
		await two.BobBrowser.PostAsJsonAsync(Constants.Push.UnsubscribePath, new { endpoint = aliceOnly });
		Assert.Equal(2, store.GetAll(two.Alice.Id).Count);

		await two.BobBrowser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription(shared));
		await aliceDesktop.PostEventsAsync(Ask("for alice"));
		await bobDesktop.PostEventsAsync(Ask("for bob"));
		var sent = await sender.WaitForAsync(2);

		Assert.Equal([(aliceOnly, "for alice"), (shared, "for bob")], sent.Select(s => (s.Subscription.Endpoint, s.Message.Body)).Order());
	}

	[Theory]
	[InlineData("https://fcm.googleapis.com/fcm/send/x", true)]
	[InlineData("https://web.push.apple.com/x", true)]
	[InlineData("https://updates.push.services.mozilla.com/wpush/v2/x", true)]
	[InlineData("https://wns2-par02p.notify.windows.com/w/?token=x", true)]
	[InlineData("https://FCM.googleapis.com:443/x", true)]
	[InlineData("http://fcm.googleapis.com/x", false)]
	[InlineData("https://fcm.googleapis.com:8443/x", false)]
	[InlineData("https://user@fcm.googleapis.com/x", false)]
	[InlineData("https://evil-push.apple.com.example.test/x", false)]
	[InlineData("https://xpush.apple.com/x", false)]
	[InlineData("https://push.apple.com/x", false)]
	[InlineData("https://a.fcm.googleapis.com/x", false)]
	[InlineData("https://127.0.0.1/x", false)]
	[InlineData("https://[::1]/x", false)]
	[InlineData("https://localhost/x", false)]
	[InlineData("https://push.example.test/x", false)]
	public async Task TC_WA_38_Only_known_push_services_are_accepted(string endpoint, bool accepted)
	{
		var factory = new TessynWebFactory { PushSender = new FakePushSender() };
		factory.Without("TessynWeb:Push:AllowedHosts:0");
		await using var two = await TwoAccounts.StartAsync(factory);

		var response = await two.AliceBrowser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription(endpoint));

		Assert.Equal(accepted ? HttpStatusCode.NoContent : HttpStatusCode.BadRequest, response.StatusCode);
	}

	[Fact]
	public async Task TC_WA_38_A_configured_list_replaces_the_built_in_one()
	{
		await using var two = await TwoAccounts.StartAsync();

		var response = await two.AliceBrowser.PostAsJsonAsync(Constants.Push.SubscribePath, Subscription("https://fcm.googleapis.com/x"));

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
	}
}
