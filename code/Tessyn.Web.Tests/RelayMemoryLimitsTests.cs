using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Tessyn.Web.Link;
using Tessyn.Web.Models;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <summary>TC.WA.35: the limits on the size of what waits or is being read for one account, and that the other account does not notice.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class RelayMemoryLimitsTests
{
	private const int Megabyte = 1_000_000;

	private static JsonElement Params(int chars)
	{
		using var document = JsonDocument.Parse("{\"t\":\"" + new string('x', chars) + "\"}");
		return document.RootElement.Clone();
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

	/// <summary>A negative check: gives a request that should be waiting the time to prove that it is not.</summary>
	private static async Task AssertStillWaitingAsync(Task task) =>
		Assert.NotSame(task, await Task.WhenAny(task, Task.Delay(300)));

	private static Task<HttpResponseMessage> PostAsDesktopAsync(HttpClient http, string path, TestAccount account, HttpContent body, CancellationToken cancellationToken = default)
	{
		var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = body };
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account.LinkToken);
		return http.SendAsync(request, cancellationToken);
	}

	private static Task<HttpResponseMessage> PostAsBrowserAsync(HttpClient browser, string path, HttpContent body) =>
		browser.SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = body });

	[Fact]
	public async Task TC_WA_35_Over_16_MB_waiting_for_the_desktop_counts_as_offline()
	{
		await using var two = await TwoAccounts.StartAsync();
		var hub = two.Factory.RuntimeOf(two.Alice.Id).Hub;
		var link = hub.Connect("silent");
		var bobs = two.Factory.RuntimeOf(two.Bob.Id).Hub.Connect("silent");
		using var given = new CancellationTokenSource();
		await given.CancelAsync();
		var large = Params(Megabyte);

		for (var i = 0; i < 16; i++)
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hub.SendAsync("client.hello", large, given.Token));

		var refused = await hub.SendAsync("client.hello", large, given.Token);

		Assert.Contains(Constants.JsonRpc.DaemonOffline.ToString(), refused.ErrorJson, StringComparison.Ordinal);
		Assert.True(bobs.TryEnqueue(new string('x', Megabyte)));

		// What has been written to the desktop no longer counts.
		Assert.True(link.Frames.TryRead(out var written));
		link.Written(written);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hub.SendAsync("client.hello", large, given.Token));
	}

	[Fact]
	public async Task TC_WA_35_A_desktop_that_reads_takes_far_more_than_16_MB_over_time()
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var desktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		var hub = two.Factory.RuntimeOf(two.Alice.Id).Hub;
		var large = Params(Megabyte);

		for (var i = 0; i < 20; i++)
		{
			var call = hub.SendAsync("client.hello", large, CancellationToken.None);
			using var request = await desktop.ReadRequestAsync();
			await desktop.ReplyAsync(request.RootElement.GetProperty("id").GetString()!, "1");
			Assert.False((await call).IsError);
		}
	}

	[Fact]
	public async Task TC_WA_35_Unfinished_requests_hold_at_most_16_MB_of_params()
	{
		await using var two = await TwoAccounts.StartAsync();
		var alice = two.Factory.RuntimeOf(two.Alice.Id).Delivery;
		var bob = two.Factory.RuntimeOf(two.Bob.Id).Delivery;
		var large = Params(Megabyte);
		for (var i = 0; i < 16; i++)
			Assert.NotNull(alice.Accept("r" + i, "session.send", large));

		Assert.Null(alice.Accept("too-much", "session.send", large));
		Assert.NotNull(alice.Accept("r0", "session.send", large));
		Assert.NotNull(alice.Accept("small", "session.send", null));
		Assert.NotNull(bob.Accept("too-much", "session.send", large));

		var connections = two.Factory.Services.GetRequiredService<Accounts.IAccountConnections>();
		connections.Forget(two.Alice.Id);
		connections.Forget(two.Bob.Id);
	}

	[Fact]
	public async Task TC_WA_35_Finished_requests_no_longer_count_their_params()
	{
		var factory = new TessynWebFactory();
		factory.Set("TessynWeb:Delivery:MaxAttempts", "1");
		await using var two = await TwoAccounts.StartAsync(factory);
		var alice = two.Factory.RuntimeOf(two.Alice.Id).Delivery;
		var large = Params(Megabyte);

		for (var i = 0; i < 40; i++)
		{
			Assert.NotNull(alice.Accept("r" + i, "session.send", large));
			await WaitForAsync(() => alice.Find("r" + i)!.State == Constants.Delivery.StateFailed);
		}
	}

	[Fact]
	public async Task TC_WA_35_Only_8_link_bodies_of_an_account_are_read_at_once()
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		await using var bobDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Bob.LinkToken);
		using var http = two.Factory.Server.CreateClient();
		var gate = two.Factory.RuntimeOf(two.Alice.Id).LinkBodies;
		var bodies = new List<StalledContent>();
		var stalled = new List<Task<HttpResponseMessage>>();
		for (var i = 0; i < Constants.Limits.LinkBodiesAtOnce; i++)
		{
			// Replies and events share the slots.
			var reply = i % 2 == 0;
			bodies.Add(reply ? new StalledContent("[", "]") : new StalledContent("{\"events\":[", "]}"));
			stalled.Add(PostAsDesktopAsync(http, reply ? Constants.Paths.LinkReply : Constants.Paths.LinkEvents, two.Alice, bodies[i]));
		}

		await WaitForAsync(() => gate.Free == 0);
		var ninth = aliceDesktop.PostEventsAsync("[]");
		using var given = new CancellationTokenSource();
		var abandoned = PostAsDesktopAsync(http, Constants.Paths.LinkEvents, two.Alice, new StringContent("{}"), given.Token);
		var bobs = await bobDesktop.PostEventsAsync("[]");
		var aliceCall = TwoAccounts.RpcAsync(two.AliceBrowser);
		using var toAlice = await aliceDesktop.ReadRequestAsync();

		Assert.Equal(HttpStatusCode.NoContent, bobs.StatusCode);
		await AssertStillWaitingAsync(ninth);
		await given.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);

		bodies.ForEach(b => b.Release());
		Assert.All(await Task.WhenAll(stalled), r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
		Assert.Equal(HttpStatusCode.NoContent, (await ninth).StatusCode);
		await aliceDesktop.ReplyAsync(toAlice.RootElement.GetProperty("id").GetString()!, "1");
		using var answer = await aliceCall;
		Assert.Equal(1, answer.RootElement.GetProperty("result").GetInt32());
		await WaitForAsync(() => gate.Free == Constants.Limits.LinkBodiesAtOnce);
	}

	[Fact]
	public async Task TC_WA_35_Only_16_call_bodies_of_an_account_are_read_at_once()
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		using var browser = two.Factory.CreateBrowser(followRedirects: false);
		(await browser.PostAsJsonAsync(Constants.Paths.Login, new LoginRequest(two.Alice.Email, two.Alice.Password))).EnsureSuccessStatusCode();
		var gate = two.Factory.RuntimeOf(two.Alice.Id).RpcBodies;
		var bodies = Enumerable.Range(0, Constants.Limits.RpcBodiesAtOnce)
			.Select(_ => new StalledContent("{\"jsonrpc\":\"2.0\",\"id\":1,", "\"method\":\"no.such\"}"))
			.ToList();
		var stalled = bodies.Select(b => PostAsBrowserAsync(browser, Constants.Paths.Rpc, b)).ToList();

		await WaitForAsync(() => gate.Free == 0);
		var next = TwoAccounts.RpcAsync(two.AliceBrowser, "no.such");
		using var bobs = await TwoAccounts.RpcAsync(two.BobBrowser);
		using var aliceEvents = await aliceDesktop.PostEventsAsync("[]");

		Assert.Equal(Constants.JsonRpc.DaemonOffline, TwoAccounts.ErrorCode(bobs));
		Assert.Equal(HttpStatusCode.NoContent, aliceEvents.StatusCode);
		await AssertStillWaitingAsync(next);

		bodies.ForEach(b => b.Release());
		Assert.All(await Task.WhenAll(stalled), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
		using var answer = await next;
		Assert.Equal(Constants.JsonRpc.MethodNotFound, TwoAccounts.ErrorCode(answer));
		await WaitForAsync(() => gate.Free == Constants.Limits.RpcBodiesAtOnce);
	}

	[Fact]
	public async Task TC_WA_35_A_call_waiting_for_the_desktop_holds_no_slot()
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var desktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		var calls = Enumerable.Range(0, Constants.Limits.RpcBodiesAtOnce + 4).Select(_ => TwoAccounts.RpcAsync(two.AliceBrowser)).ToList();
		var ids = new List<string>();

		foreach (var _ in calls)
		{
			using var request = await desktop.ReadRequestAsync();
			ids.Add(request.RootElement.GetProperty("id").GetString()!);
		}

		foreach (var id in ids)
			await desktop.ReplyAsync(id, "1");

		foreach (var answer in await Task.WhenAll(calls))
		{
			using (answer)
				Assert.Equal(1, answer.RootElement.GetProperty("result").GetInt32());
		}
	}

	[Theory]
	[InlineData('x')]
	[InlineData(' ')]
	public async Task TC_WA_35_An_oversized_nodeId_field_is_refused_without_reading_it_to_the_end(char filler)
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var desktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		using var browser = two.Factory.CreateBrowser(followRedirects: false);
		(await browser.PostAsJsonAsync(Constants.Paths.Login, new LoginRequest(two.Alice.Email, two.Alice.Password))).EnsureSuccessStatusCode();
		var body = new StalledContent(
			"--edge\r\nContent-Disposition: form-data; name=\"nodeId\"\r\n\r\n" + new string(filler, 100_000),
			"\r\n--edge--\r\n",
			"multipart/form-data; boundary=edge");

		// The body never ends while the answer is awaited, so a server that read the whole field would not answer.
		using var response = await PostAsBrowserAsync(browser, Constants.Paths.Attachments, body).WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		Assert.Equal(Constants.Attachments.MissingNodeIdMessage, (await response.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
		body.Release();
	}

	[Fact]
	public async Task TC_WA_35_White_space_around_the_nodeId_is_tolerated()
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var desktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		var form = new MultipartFormDataContent
		{
			{ new StringContent("  node-1 \r\n"), Constants.Attachments.NodeIdField },
			{ new ByteArrayContent([1]), Constants.Attachments.FileField, "a.bin" },
		};

		var upload = two.AliceBrowser.PostAsync(Constants.Paths.Attachments, form);
		using var fetch = await desktop.ReadRequestAsync();
		await desktop.ReplyAsync(fetch.RootElement.GetProperty("id").GetString()!, "{}");

		Assert.Equal("node-1", fetch.RootElement.GetProperty("params").GetProperty("nodeId").GetString());
		Assert.Equal(HttpStatusCode.OK, (await upload).StatusCode);
	}

	[Fact]
	public async Task TC_WA_35_A_late_reply_never_matches_a_call_of_a_fresh_relay()
	{
		var clock = new ManualTimeProvider();
		await using var two = await TwoAccounts.StartAsync(new TessynWebFactory { Time = clock });
		var first = two.Factory.RuntimeOf(two.Alice.Id).Hub;
		var link = first.Connect("pc");
		using var given = new CancellationTokenSource();
		await given.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.SendAsync("client.hello", null, given.Token));
		Assert.True(link.Frames.TryRead(out var old));
		first.Disconnect(link);
		clock.Advance(TimeSpan.FromMinutes(61));
		two.Factory.Services.GetRequiredService<RelayHousekeeping>().RunOnce();

		var fresh = two.Factory.RuntimeOf(two.Alice.Id).Hub;
		var freshLink = fresh.Connect("pc");
		var call = fresh.SendAsync("client.hello", null, CancellationToken.None);
		using var oldFrame = JsonDocument.Parse(old);

		Assert.NotSame(first, fresh);
		Assert.False(fresh.CompleteReply(oldFrame.RootElement.GetProperty("id").GetString()!, new RpcOutcome("1", null)));
		Assert.False(call.IsCompleted);
		fresh.Disconnect(freshLink);
		await call;
	}
}
