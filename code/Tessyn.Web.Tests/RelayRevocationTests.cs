using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.Link;
using Tessyn.Web.Push;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <summary>Sign-out, new password, new token, suspension and deletion end what is open, also when they happen while it is being opened.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class RelayRevocationTests
{
	private static void SignOut(TwoAccounts two) => two.Factory.Services.GetRequiredService<AuthSessionService>().SignOutEverywhere(two.Alice.Id);

	private static void Disconnect(TwoAccounts two, Func<Account, Account> change)
	{
		var connections = two.Factory.Services.GetRequiredService<IAccountConnections>();
		two.Factory.Accounts.Update(two.Alice.Id, change);
		connections.DisconnectBrowsers(two.Alice.Id);
		connections.DisconnectDesktop(two.Alice.Id);
	}

	private static void Revoke(TwoAccounts two, string how)
	{
		if (how == "signOut")
			SignOut(two);
		else if (how == "password")
			Disconnect(two, a => a with { PasswordHash = TessynWebFactory.HashFor("another password entirely"), Epoch = "new" });
		else if (how == "suspend")
			Disconnect(two, a => a with { Status = AccountStatus.Suspended, Epoch = "new" });
		else
			Disconnect(two, a => a with { LinkTokenSha256 = TessynWebFactory.LinkTokenSha256().Replace('a', 'b') });
	}

	[Theory]
	[InlineData("signOut")]
	[InlineData("password")]
	[InlineData("suspend")]
	public async Task TC_WA_36_A_revocation_between_the_check_and_the_subscription_leaves_no_stream(string how)
	{
		var clock = new HookTimeProvider();
		await using var two = await TwoAccounts.StartAsync(new TessynWebFactory { Time = clock });
		clock.RunInside(typeof(DaemonLinkHub), nameof(DaemonLinkHub.Subscribe), () => Revoke(two, how));

		await using var events = await SseClient.OpenAsync(two.AliceBrowser, Constants.Paths.Events);

		Assert.True(clock.Fired);
		Assert.Equal(HttpStatusCode.Unauthorized, events.Response.StatusCode);
		await using var bob = await TwoAccounts.EventsAsync(two.BobBrowser);
	}

	[Fact]
	public async Task TC_WA_36_A_stream_ends_with_the_absolute_lifetime_of_its_sign_in()
	{
		var clock = new SteppedTimeProvider();
		using var factory = new TessynWebFactory { Time = clock };
		await using var daemon = await FakeDaemon.ConnectAsync(factory);
		using var browser = await factory.CreateLoggedInBrowserAsync();
		await using var events = await TwoAccounts.EventsAsync(browser);

		clock.Advance(TimeSpan.FromDays(29));
		await daemon.PostEventsAsync("[{\"method\":\"session.changed\",\"params\":{\"day\":29}}]");
		Assert.Contains("29", (await events.NextDataAsync()).Data, StringComparison.Ordinal);

		clock.Advance(TimeSpan.FromDays(1));
		Assert.True(await events.EndsAsync());
		Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync(Constants.Paths.Me)).StatusCode);
	}

	[Theory]
	[InlineData("token")]
	[InlineData("suspend")]
	public async Task TC_WA_36_A_revocation_between_the_check_and_the_connect_leaves_no_desktop(string how)
	{
		var clock = new HookTimeProvider();
		await using var two = await TwoAccounts.StartAsync(new TessynWebFactory { Time = clock });
		clock.RunInside(typeof(DaemonLinkHub), nameof(DaemonLinkHub.Connect), () => Revoke(two, how));
		using var desktop = two.Factory.CreateDaemonHttp();
		desktop.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", two.Alice.LinkToken);

		using var response = await desktop.GetAsync(Constants.Paths.LinkStream, HttpCompletionOption.ResponseHeadersRead);

		Assert.True(clock.Fired);
		Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
		Assert.False(two.Factory.Services.GetRequiredService<IAccountConnections>().IsDesktopOnline(two.Alice.Id));
	}

	[Fact]
	public async Task TC_WA_36_A_sign_out_while_a_notification_address_is_saved_leaves_none()
	{
		var clock = new HookTimeProvider();
		await using var two = await TwoAccounts.StartAsync(new TessynWebFactory { Time = clock, PushSender = new FakePushSender() });
		clock.RunInside(typeof(PushSubscriptionStore), nameof(PushSubscriptionStore.Add), () => SignOut(two));

		var response = await two.AliceBrowser.PostAsJsonAsync(Constants.Push.SubscribePath,
			new { endpoint = "https://push.example.test/x", keys = new { p256dh = "k", auth = "a" } });

		Assert.True(clock.Fired);
		Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
		Assert.Empty(two.Factory.Services.GetRequiredService<PushSubscriptionStore>().GetAll(two.Alice.Id));
	}

	[Theory]
	[InlineData("password")]
	[InlineData("suspend")]
	[InlineData("token")]
	public async Task TC_WA_36_A_revocation_ends_what_is_open_for_that_account_only(string how)
	{
		await using var two = await TwoAccounts.StartAsync();
		await using var aliceDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Alice.LinkToken);
		await using var bobDesktop = await FakeDaemon.ConnectAsync(two.Factory, two.Bob.LinkToken);
		await using var aliceEvents = await TwoAccounts.EventsAsync(two.AliceBrowser);
		await using var bobEvents = await TwoAccounts.EventsAsync(two.BobBrowser);

		Revoke(two, how);

		Assert.True(await aliceDesktop.Stream.EndsAsync());
		Assert.True(await aliceEvents.EndsAsync());
		Assert.True(two.Factory.RuntimeOf(two.Bob.Id).Hub.IsOnline);
		two.Factory.RuntimeOf(two.Bob.Id).Hub.PublishJson("still.here", "{}");
		Assert.Contains("still.here", (await bobEvents.NextDataAsync()).Data, StringComparison.Ordinal);
	}

	[Fact]
	public async Task TC_WA_36_Forgetting_an_account_stops_its_deliveries_and_deletes_its_uploads()
	{
		await using var two = await TwoAccounts.StartAsync();
		var blobs = two.Factory.Services.GetRequiredService<BlobStore>();
		var alices = await blobs.SaveAsync(two.Alice.Id, new MemoryStream([1, 2, 3]), 100, CancellationToken.None);
		var bobs = await blobs.SaveAsync(two.Bob.Id, new MemoryStream([4]), 100, CancellationToken.None);
		var delivery = two.Factory.RuntimeOf(two.Alice.Id).Delivery;
		using var accepted = await TwoAccounts.RpcAsync(two.AliceBrowser, "session.send", "r1");

		two.Factory.Services.GetRequiredService<IAccountConnections>().Forget(two.Alice.Id);

		// Without the cancel the retries go on for more than half a minute.
		var until = DateTime.UtcNow.AddSeconds(5);
		while (delivery.Find("r1")!.State != Constants.Delivery.StateFailed && DateTime.UtcNow < until)
			await Task.Delay(20);

		Assert.Equal(Constants.Delivery.StateFailed, delivery.Find("r1")!.State);
		Assert.False(File.Exists(alices.Path));
		Assert.False(blobs.TryClaim(two.Alice.Id, alices.Id, out _));
		Assert.True(blobs.TryClaim(two.Bob.Id, bobs.Id, out _));
		blobs.Delete(two.Bob.Id, bobs.Id);
	}
}
