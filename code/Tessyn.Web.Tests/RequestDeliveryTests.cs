using System.Net;
using System.Text;
using System.Text.Json;
using Tessyn.Web.Link;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <summary>Two-phase delivery of mutating browser calls: 202 at once, background forwarding with retries, progress events, idempotent repeats.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class RequestDeliveryTests
{
	private const string SendBody = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"session.send\",\"requestId\":\"req-1\",\"params\":{\"nodeId\":\"abc\",\"text\":\"hi\"}}";

	private static TessynWebFactory Fast(int attempts = 5) => new TessynWebFactory()
		.Set("TessynWeb:Delivery:MaxAttempts", attempts.ToString())
		.Set("TessynWeb:Delivery:BackoffSeconds:0", "0")
		.Set("TessynWeb:Delivery:BackoffSeconds:1", "0.2")
		.Set("TessynWeb:Delivery:BackoffSeconds:2", "0.2")
		.Set("TessynWeb:Delivery:BackoffSeconds:3", "0.2")
		.Set("TessynWeb:Delivery:BackoffSeconds:4", "0.2");

	private static Task<HttpResponseMessage> PostAsync(HttpClient browser, string json) =>
		browser.PostAsync(Constants.Paths.Rpc, new StringContent(json, Encoding.UTF8, Constants.ContentTypes.Json));

	/// <summary>The params of the next request.progress event (link.status and other frames are skipped).</summary>
	private static async Task<JsonElement> NextProgressAsync(SseClient events)
	{
		while (true)
		{
			var frame = await events.NextDataAsync(TimeSpan.FromSeconds(10));
			using var document = JsonDocument.Parse(frame.Data!);
			if (document.RootElement.GetProperty("method").GetString() == Constants.Notifications.RequestProgress)
				return document.RootElement.GetProperty("params").Clone();
		}
	}

	[Fact]
	public async Task A_mutating_call_with_a_request_id_is_accepted_at_once_forwarded_with_the_id_and_reported_done()
	{
		using var factory = Fast();
		using var browser = await factory.CreateLoggedInBrowserAsync();
		await using var events = await SseClient.OpenAsync(browser, Constants.Paths.Events);
		await using var daemon = await FakeDaemon.ConnectAsync(factory);

		var response = await PostAsync(browser, SendBody);

		Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
		using var accepted = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		Assert.Equal("req-1", accepted.RootElement.GetProperty("requestId").GetString());
		Assert.Equal("accepted", accepted.RootElement.GetProperty("state").GetString());

		using var request = await daemon.ReadRequestAsync();
		Assert.Equal("session.send", request.RootElement.GetProperty("method").GetString());
		Assert.Equal("req-1", request.RootElement.GetProperty("requestId").GetString());
		Assert.Equal("hi", request.RootElement.GetProperty("params").GetProperty("text").GetString());
		var forwarding = await NextProgressAsync(events);
		Assert.Equal("forwarding", forwarding.GetProperty("state").GetString());
		Assert.Equal(1, forwarding.GetProperty("attempt").GetInt32());
		Assert.Equal(5, forwarding.GetProperty("maxAttempts").GetInt32());

		await daemon.ReplyAsync(request.RootElement.GetProperty("id").GetString()!, "{\"accepted\":true,\"queued\":false}");
		var done = await NextProgressAsync(events);

		Assert.Equal("done", done.GetProperty("state").GetString());
		Assert.Equal("req-1", done.GetProperty("requestId").GetString());
		Assert.True(done.GetProperty("result").GetProperty("accepted").GetBoolean());
	}

	[Fact]
	public async Task An_offline_desktop_is_retried_and_the_retry_number_is_reported_until_it_answers()
	{
		using var factory = Fast();
		using var browser = await factory.CreateLoggedInBrowserAsync();
		await using var events = await SseClient.OpenAsync(browser, Constants.Paths.Events);

		var response = await PostAsync(browser, SendBody);
		Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
		var first = await NextProgressAsync(events);
		var retrying = await NextProgressAsync(events);

		Assert.Equal("forwarding", first.GetProperty("state").GetString());
		Assert.Equal("retrying", retrying.GetProperty("state").GetString());
		Assert.Equal(2, retrying.GetProperty("attempt").GetInt32());

		await using var daemon = await FakeDaemon.ConnectAsync(factory);
		using var request = await daemon.ReadRequestAsync();
		await daemon.ReplyAsync(request.RootElement.GetProperty("id").GetString()!, "{\"accepted\":true}");

		JsonElement last;
		do
		{
			last = await NextProgressAsync(events);
		}
		while (last.GetProperty("state").GetString() == "retrying");

		Assert.Equal("done", last.GetProperty("state").GetString());
		Assert.True(last.GetProperty("attempt").GetInt32() >= 2);
	}

	[Fact]
	public async Task When_every_attempt_finds_the_desktop_offline_the_request_fails_after_the_last_one()
	{
		using var factory = Fast(attempts: 3);
		using var browser = await factory.CreateLoggedInBrowserAsync();
		await using var events = await SseClient.OpenAsync(browser, Constants.Paths.Events);

		await PostAsync(browser, SendBody);
		var states = new List<string>();
		JsonElement last;
		do
		{
			last = await NextProgressAsync(events);
			states.Add($"{last.GetProperty("state").GetString()}:{last.GetProperty("attempt").GetInt32()}");
		}
		while (last.GetProperty("state").GetString() != "failed");

		Assert.Equal(new[] { "forwarding:1", "retrying:2", "retrying:3", "failed:3" }, states);
		Assert.Equal(-32001, last.GetProperty("error").GetProperty("code").GetInt32());
	}

	[Fact]
	public async Task A_silent_desktop_is_retried_with_the_same_request_id()
	{
		using var factory = Fast().Set("TessynWeb:Link:RequestTimeoutSeconds", "0.3");
		using var browser = await factory.CreateLoggedInBrowserAsync();
		await using var events = await SseClient.OpenAsync(browser, Constants.Paths.Events);
		await using var daemon = await FakeDaemon.ConnectAsync(factory);

		await PostAsync(browser, SendBody);
		using var firstRequest = await daemon.ReadRequestAsync();
		using var secondRequest = await daemon.ReadRequestAsync();   // the retry after the first attempt timed out

		Assert.Equal("req-1", firstRequest.RootElement.GetProperty("requestId").GetString());
		Assert.Equal("req-1", secondRequest.RootElement.GetProperty("requestId").GetString());
		Assert.NotEqual(firstRequest.RootElement.GetProperty("id").GetString(), secondRequest.RootElement.GetProperty("id").GetString());

		await daemon.ReplyAsync(secondRequest.RootElement.GetProperty("id").GetString()!, "{\"accepted\":true}");
		JsonElement last;
		do
		{
			last = await NextProgressAsync(events);
		}
		while (last.GetProperty("state").GetString() is "forwarding" or "retrying");

		Assert.Equal("done", last.GetProperty("state").GetString());
		Assert.Equal(2, last.GetProperty("attempt").GetInt32());
	}

	[Fact]
	public async Task An_error_answered_by_the_desktop_is_final_and_never_retried()
	{
		using var factory = Fast();
		using var browser = await factory.CreateLoggedInBrowserAsync();
		await using var events = await SseClient.OpenAsync(browser, Constants.Paths.Events);
		await using var daemon = await FakeDaemon.ConnectAsync(factory);

		await PostAsync(browser, SendBody);
		using var request = await daemon.ReadRequestAsync();
		await daemon.ReplyErrorAsync(request.RootElement.GetProperty("id").GetString()!, -32000, "Session not found");

		JsonElement last;
		do
		{
			last = await NextProgressAsync(events);
		}
		while (last.GetProperty("state").GetString() == "forwarding");

		Assert.Equal("failed", last.GetProperty("state").GetString());
		Assert.Equal(-32000, last.GetProperty("error").GetProperty("code").GetInt32());
		Assert.Equal("Session not found", last.GetProperty("error").GetProperty("message").GetString());
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => daemon.ReadRequestAsync(TimeSpan.FromMilliseconds(500)));
	}

	[Fact]
	public async Task A_repeated_request_id_is_not_forwarded_again_and_answers_with_the_outcome()
	{
		using var factory = Fast();
		using var browser = await factory.CreateLoggedInBrowserAsync();
		await using var events = await SseClient.OpenAsync(browser, Constants.Paths.Events);
		await using var daemon = await FakeDaemon.ConnectAsync(factory);

		await PostAsync(browser, SendBody);
		using var request = await daemon.ReadRequestAsync();
		await daemon.ReplyAsync(request.RootElement.GetProperty("id").GetString()!, "{\"accepted\":true}");
		JsonElement last;
		do
		{
			last = await NextProgressAsync(events);
		}
		while (last.GetProperty("state").GetString() != "done");

		var again = await PostAsync(browser, SendBody);

		Assert.Equal(HttpStatusCode.Accepted, again.StatusCode);
		using var body = JsonDocument.Parse(await again.Content.ReadAsStringAsync());
		Assert.Equal("done", body.RootElement.GetProperty("state").GetString());
		Assert.True(body.RootElement.GetProperty("result").GetProperty("accepted").GetBoolean());
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => daemon.ReadRequestAsync(TimeSpan.FromMilliseconds(500)));
	}

	[Fact]
	public async Task The_outcome_of_a_request_can_be_asked_for_and_an_unknown_id_is_404()
	{
		using var factory = Fast();
		using var browser = await factory.CreateLoggedInBrowserAsync();
		await using var events = await SseClient.OpenAsync(browser, Constants.Paths.Events);
		await using var daemon = await FakeDaemon.ConnectAsync(factory);

		await PostAsync(browser, SendBody);
		using var request = await daemon.ReadRequestAsync();
		await daemon.ReplyAsync(request.RootElement.GetProperty("id").GetString()!, "{\"accepted\":true,\"queued\":true}");
		JsonElement last;
		do
		{
			last = await NextProgressAsync(events);
		}
		while (last.GetProperty("state").GetString() != "done");

		var known = await browser.GetAsync("/api/requests/req-1");
		var unknown = await browser.GetAsync("/api/requests/nope");

		Assert.Equal(HttpStatusCode.OK, known.StatusCode);
		using var body = JsonDocument.Parse(await known.Content.ReadAsStringAsync());
		Assert.Equal("done", body.RootElement.GetProperty("state").GetString());
		Assert.True(body.RootElement.GetProperty("result").GetProperty("queued").GetBoolean());
		Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
	}

	[Fact]
	public async Task A_read_with_a_request_id_stays_synchronous_and_a_bad_id_is_rejected()
	{
		using var factory = Fast();
		using var browser = await factory.CreateLoggedInBrowserAsync();
		await using var daemon = await FakeDaemon.ConnectAsync(factory);

		var read = PostAsync(browser, "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"session.get\",\"requestId\":\"r2\",\"params\":{\"nodeId\":\"abc\"}}");
		using var request = await daemon.ReadRequestAsync();
		await daemon.ReplyAsync(request.RootElement.GetProperty("id").GetString()!, "{\"name\":\"S\"}");
		var readResponse = await read;
		var bad = await PostAsync(browser, "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"session.send\",\"requestId\":\"has space\",\"params\":{}}");

		Assert.Equal(HttpStatusCode.OK, readResponse.StatusCode);
		Assert.False(request.RootElement.TryGetProperty("requestId", out _));
		Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
		using var badBody = JsonDocument.Parse(await bad.Content.ReadAsStringAsync());
		Assert.Equal(-32602, badBody.RootElement.GetProperty("error").GetProperty("code").GetInt32());
	}

	[Fact]
	public async Task A_mutating_call_without_a_request_id_is_still_relayed_synchronously()
	{
		using var factory = Fast();
		using var browser = await factory.CreateLoggedInBrowserAsync();
		await using var daemon = await FakeDaemon.ConnectAsync(factory);

		var call = PostAsync(browser, "{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"session.stop\",\"params\":{\"nodeId\":\"abc\"}}");
		using var request = await daemon.ReadRequestAsync();
		await daemon.ReplyAsync(request.RootElement.GetProperty("id").GetString()!, "{\"stopped\":true}");
		var response = await call;

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.False(request.RootElement.TryGetProperty("requestId", out _));
	}

	[Fact]
	public void The_mutating_methods_are_the_state_changing_calls_of_the_allowlist()
	{
		var allowlist = new RemoteMethodAllowlist();
		var expected = new[]
		{
			"tree.createSession", "recent.hide", "session.send", "session.stop", "session.compact", "session.setFavorite",
			"session.setStreaming", "session.switchProfile", "attention.reply", "attention.dismiss",
			"session.queue.remove", "session.queue.sendNow", "session.queue.deliver", "session.queue.discard",
		};

		Assert.Equal(expected.OrderBy(x => x), allowlist.MutatingMethodNames.OrderBy(x => x));
		Assert.All(expected, m => Assert.True(allowlist.IsAllowed(m) && allowlist.IsMutating(m)));
		Assert.False(allowlist.IsMutating("session.get"));
	}
}
