using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Tessyn.Web.Link;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <summary>TC.WA.35: every limit of what one account may make the server hold, and that the other account does not notice.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class RelayLimitsTests
{
	private static string Text(int chars) => "{\"t\":\"" + new string('x', chars) + "\"}";

	[Fact]
	public async Task TC_WA_35_The_21st_browser_stream_ends_the_oldest_one()
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var bob = await TwoAccounts.EventsAsync(two.BobBrowser);
		var streams = new List<SseClient>();
		try
		{
			for (var i = 0; i <= Constants.Limits.MaxBrowserStreams; i++)
				streams.Add(await TwoAccounts.EventsAsync(two.AliceBrowser));

			Assert.True(await streams[0].EndsAsync());
			two.Factory.RuntimeOf(two.Alice.Id).Hub.PublishJson("still.alice", "{}");
			foreach (var stream in streams.Skip(1))
				Assert.Contains("still.alice", (await stream.NextDataAsync()).Data, StringComparison.Ordinal);

			two.Factory.RuntimeOf(two.Bob.Id).Hub.PublishJson("still.bob", "{}");
			Assert.Contains("still.bob", (await bob.NextDataAsync()).Data, StringComparison.Ordinal);
		}
		finally
		{
			foreach (var stream in streams)
				await stream.DisposeAsync();
		}
	}

	[Fact]
	public async Task TC_WA_35_The_65th_call_in_flight_is_refused()
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		await using var bobDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Bob.LinkToken);
		var hub = two.Factory.RuntimeOf(two.Alice.Id).Hub;
		using var stop = new CancellationTokenSource();
		var waiting = Enumerable.Range(0, Constants.Limits.MaxCallsInFlight).Select(_ => hub.SendAsync("client.hello", null, stop.Token)).ToList();

		using var refused = await TwoAccounts.RpcAsync(two.AliceBrowser);
		var bobCall = TwoAccounts.RpcAsync(two.BobBrowser);
		using var toBob = await bobDesktop.ReadRequestAsync();
		await bobDesktop.ReplyAsync(toBob.RootElement.GetProperty("id").GetString()!, "1");
		using var bobAnswer = await bobCall;

		Assert.Equal(Constants.JsonRpc.TooManyRequests, TwoAccounts.ErrorCode(refused));
		Assert.Equal(Constants.JsonRpc.TooManyRequestsMessage, refused.RootElement.GetProperty("error").GetProperty("message").GetString());
		Assert.Equal(1, bobAnswer.RootElement.GetProperty("result").GetInt32());
		await stop.CancelAsync();
	}

	[Fact]
	public async Task TC_WA_35_A_desktop_that_does_not_read_counts_as_offline_after_256_frames()
	{
		await using var two = await TwoAccounts.StartAsync();
		var hub = two.Factory.RuntimeOf(two.Alice.Id).Hub;
		var other = two.Factory.RuntimeOf(two.Bob.Id).Hub;
		hub.Connect("silent");
		var bobs = other.Connect("silent");
		using var given = new CancellationTokenSource();
		await given.CancelAsync();

		// A call that is given up leaves its frame in the queue.
		for (var i = 0; i < Constants.Limits.DaemonQueue; i++)
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hub.SendAsync("client.hello", null, given.Token));

		var refused = await hub.SendAsync("client.hello", null, given.Token);

		Assert.Contains(Constants.JsonRpc.DaemonOffline.ToString(), refused.ErrorJson, StringComparison.Ordinal);
		Assert.True(bobs.TryEnqueue("x"));
	}

	[Fact]
	public async Task TC_WA_35_An_event_over_1_MB_is_not_kept_and_the_browsers_resync()
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		await using var alice = await TwoAccounts.EventsAsync(two.AliceBrowser);
		await using var bob = await TwoAccounts.EventsAsync(two.BobBrowser);
		var hub = two.Factory.RuntimeOf(two.Alice.Id).Hub;
		var before = hub.PublishJson("small", "{}");
		await alice.NextDataAsync();

		await aliceDesktop.PostEventsAsync($"[{{\"method\":\"huge\",\"params\":{Text(Constants.Limits.MaxEventChars)}}}]");
		var frame = await alice.NextDataAsync();

		Assert.Contains(Constants.Notifications.Resync, frame.Data, StringComparison.Ordinal);
		Assert.Equal((before + 1).ToString(), frame.Id);
		await using var resumed = await TwoAccounts.EventsAsync(two.AliceBrowser, before.ToString());
		Assert.Contains(Constants.Notifications.Resync, (await resumed.NextDataAsync()).Data, StringComparison.Ordinal);
		two.Factory.RuntimeOf(two.Bob.Id).Hub.PublishJson("still.bob", "{}");
		Assert.Contains("still.bob", (await bob.NextDataAsync()).Data, StringComparison.Ordinal);
	}

	[Fact]
	public async Task TC_WA_35_The_event_buffer_holds_8_MB_and_drops_the_oldest()
	{
		await using var two = await TwoAccounts.StartAsync();
		var alice = two.Factory.RuntimeOf(two.Alice.Id).Hub;
		var bob = two.Factory.RuntimeOf(two.Bob.Id).Hub;
		var bobFirst = bob.PublishJson("kept", "{}");
		bob.PublishJson("kept", "{}");
		var sent = Enumerable.Range(0, 12).Select(_ => alice.PublishJson("big", Text(900_000))).ToList();

		var tooOld = alice.Subscribe(sent[0]);
		var recent = alice.Subscribe(sent[^4]);
		var others = bob.Subscribe(bobFirst);

		Assert.Contains(tooOld.Initial, f => f.Data.Contains(Constants.Notifications.Resync, StringComparison.Ordinal));
		Assert.Equal(sent.TakeLast(3), recent.Initial.Skip(1).Select(f => f.Id!.Value));
		Assert.True(recent.Initial.Sum(f => (long)f.Data.Length) <= Constants.Limits.RingBufferChars);
		Assert.Contains(others.Initial, f => f.Data.Contains("kept", StringComparison.Ordinal));
	}

	[Fact]
	public async Task TC_WA_35_A_browser_with_8_MB_or_2000_frames_waiting_is_ended()
	{
		await using var two = await TwoAccounts.StartAsync();
		var alice = two.Factory.RuntimeOf(two.Alice.Id).Hub;
		var bob = two.Factory.RuntimeOf(two.Bob.Id).Hub;
		var slowBySize = alice.Subscribe(null);
		var reading = alice.Subscribe(null);
		var other = bob.Subscribe(null);

		for (var i = 0; i < 12; i++)
		{
			alice.PublishJson("big", Text(900_000));
			Assert.True(reading.Live.TryRead(out var frame));
			reading.Written(frame);
		}

		Assert.True(slowBySize.Ended.IsCancellationRequested);
		Assert.False(reading.Ended.IsCancellationRequested);

		var slowByCount = alice.Subscribe(null);
		for (var i = 0; i <= Constants.Limits.SubscriberQueue; i++)
			alice.PublishJson("small", "{}");

		Assert.True(slowByCount.Ended.IsCancellationRequested);
		Assert.False(other.Ended.IsCancellationRequested);
	}

	[Fact]
	public async Task TC_WA_35_With_200_unfinished_requests_the_next_is_refused()
	{
		await using var two = await TwoAccounts.StartAsync();
		var alice = two.Factory.RuntimeOf(two.Alice.Id).Delivery;
		for (var i = 0; i < Constants.Limits.MaxRememberedRequests; i++)
			Assert.NotNull(alice.Accept("r" + i, "session.send", null));

		using var refused = await TwoAccounts.RpcAsync(two.AliceBrowser, "session.send", "one-more");
		using var known = await TwoAccounts.RpcAsync(two.AliceBrowser, "session.send", "r0");
		using var bob = await TwoAccounts.RpcAsync(two.BobBrowser, "session.send", "one-more");

		Assert.Equal(Constants.JsonRpc.TooManyRequests, TwoAccounts.ErrorCode(refused));
		Assert.Equal("r0", known.RootElement.GetProperty("requestId").GetString());
		Assert.Equal("one-more", bob.RootElement.GetProperty("requestId").GetString());
		two.Factory.Services.GetRequiredService<Accounts.IAccountConnections>().Forget(two.Alice.Id);
		two.Factory.Services.GetRequiredService<Accounts.IAccountConnections>().Forget(two.Bob.Id);
	}

	[Fact]
	public async Task TC_WA_35_Over_200_remembered_requests_the_oldest_finished_one_is_dropped()
	{
		var factory = new TessynWebFactory();
		factory.Set("TessynWeb:Delivery:MaxAttempts", "1");
		await using var two = await TwoAccounts.StartAsync(factory);
		var alice = two.Factory.RuntimeOf(two.Alice.Id).Delivery;
		var bob = two.Factory.RuntimeOf(two.Bob.Id).Delivery;
		bob.Accept("old", "session.send", null);
		for (var i = 0; i <= Constants.Limits.MaxRememberedRequests; i++)
		{
			Assert.NotNull(alice.Accept("r" + i, "session.send", null));
			await WaitForAsync(() => alice.Find("r" + i)!.State == Constants.Delivery.StateFailed);
		}

		Assert.Null(alice.Find("r0"));
		Assert.NotNull(alice.Find("r1"));
		Assert.NotNull(bob.Find("old"));
	}

	[Fact]
	public async Task TC_WA_35_Remembered_outcomes_are_limited_in_size()
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var desktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		var delivery = two.Factory.RuntimeOf(two.Alice.Id).Delivery;

		for (var i = 0; i < 3; i++)
		{
			delivery.Accept("r" + i, "session.send", null);
			using var request = await desktop.ReadRequestAsync();
			await desktop.ReplyAsync(request.RootElement.GetProperty("id").GetString()!, Text(3_000_000));
			await WaitForAsync(() => delivery.Find("r" + i) is { State: Constants.Delivery.StateDone });
		}

		Assert.Null(delivery.Find("r0"));
		Assert.NotNull(delivery.Find("r2"));
	}

	[Fact]
	public async Task TC_WA_35_A_third_upload_at_the_same_time_is_429()
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		await using var bobDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Bob.LinkToken);
		var held = new List<Task<HttpResponseMessage>>();
		var fetches = new List<JsonDocument>();
		for (var i = 0; i < Constants.Limits.MaxConcurrentUploads; i++)
		{
			held.Add(two.AliceBrowser.PostAsync(Constants.Paths.Attachments, TwoAccounts.Upload(10)));
			fetches.Add(await aliceDesktop.ReadRequestAsync());
		}

		using var third = await two.AliceBrowser.PostAsync(Constants.Paths.Attachments, TwoAccounts.Upload(10));
		var bob = two.BobBrowser.PostAsync(Constants.Paths.Attachments, TwoAccounts.Upload(10));
		using var toBob = await bobDesktop.ReadRequestAsync();
		await bobDesktop.ReplyAsync(toBob.RootElement.GetProperty("id").GetString()!, "{}");

		Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
		Assert.Equal(HttpStatusCode.OK, (await bob).StatusCode);
		foreach (var fetch in fetches)
			await aliceDesktop.ReplyAsync(fetch.RootElement.GetProperty("id").GetString()!, "{}");

		Assert.All(await Task.WhenAll(held), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
	}

	[Fact]
	public async Task TC_WA_35_Waiting_uploads_over_the_accounts_share_are_507()
	{
		var factory = new TessynWebFactory();
		factory.Set("TessynWeb:Attachments:MaxBlobBytesPerAccount", "1000");
		await using var two = await TwoAccounts.StartAsync(factory);
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		await using var bobDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Bob.LinkToken);
		var held = two.AliceBrowser.PostAsync(Constants.Paths.Attachments, TwoAccounts.Upload(600));
		using var fetch = await aliceDesktop.ReadRequestAsync();

		using var second = await two.AliceBrowser.PostAsync(Constants.Paths.Attachments, TwoAccounts.Upload(600));
		var bob = two.BobBrowser.PostAsync(Constants.Paths.Attachments, TwoAccounts.Upload(600));
		using var toBob = await bobDesktop.ReadRequestAsync();
		await bobDesktop.ReplyAsync(toBob.RootElement.GetProperty("id").GetString()!, "{}");

		Assert.Equal(HttpStatusCode.InsufficientStorage, second.StatusCode);
		Assert.Equal(HttpStatusCode.OK, (await bob).StatusCode);
		await aliceDesktop.ReplyAsync(fetch.RootElement.GetProperty("id").GetString()!, "{}");
		Assert.Equal(HttpStatusCode.OK, (await held).StatusCode);
	}

	[Fact]
	public async Task TC_WA_35_The_21st_notification_address_is_409()
	{
		await using var two = await TwoAccounts.StartAsync();
		Task<HttpResponseMessage> Subscribe(HttpClient browser, int i) => browser.PostAsJsonAsync(Constants.Push.SubscribePath,
			new { endpoint = "https://push.example.test/" + i, keys = new { p256dh = "k", auth = "a" } });
		for (var i = 0; i < Constants.Push.MaxSubscriptions; i++)
			Assert.Equal(HttpStatusCode.NoContent, (await Subscribe(two.AliceBrowser, i)).StatusCode);

		Assert.Equal(HttpStatusCode.Conflict, (await Subscribe(two.AliceBrowser, 100)).StatusCode);
		Assert.Equal(HttpStatusCode.NoContent, (await Subscribe(two.BobBrowser, 101)).StatusCode);
	}

	[Fact]
	public async Task TC_WA_35_A_notification_keeps_only_a_short_text()
	{
		var sender = new FakePushSender();
		await using var two = await TwoAccounts.StartAsync(new TessynWebFactory { PushSender = sender });
		await using var desktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		await two.AliceBrowser.PostAsJsonAsync(Constants.Push.SubscribePath, new { endpoint = "https://push.example.test/x", keys = new { p256dh = "k", auth = "a" } });

		await desktop.PostEventsAsync($"[{{\"method\":\"attention.posted\",\"params\":{{\"itemId\":\"A1\",\"kind\":\"ask\",\"title\":\"{new string('x', 100_000)}\"}}}}]");
		var sent = await sender.WaitForAsync(1);

		Assert.Equal(Constants.Push.MaxTextLength, Assert.Single(sent).Message.Body.Length);
	}

	private static async Task WaitForAsync(Func<bool> condition)
	{
		var until = DateTime.UtcNow.AddSeconds(10);
		while (!condition())
		{
			Assert.True(DateTime.UtcNow < until, "Condition not reached");
			await Task.Delay(5);
		}
	}
}
