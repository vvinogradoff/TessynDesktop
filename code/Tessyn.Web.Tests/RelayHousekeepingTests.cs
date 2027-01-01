using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Tessyn.Web.Link;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <summary>What is held goes after its time, also when nothing happens (FR.38.24), and a dropped relay never loses events silently.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class RelayHousekeepingTests
{
	private static readonly TimeSpan PastEverything = TimeSpan.FromMinutes(61);

	private static AccountRuntimes Runtimes(TessynWebFactory factory) => factory.Services.GetRequiredService<AccountRuntimes>();

	private static RelayHousekeeping Housekeeping(TessynWebFactory factory) => factory.Services.GetRequiredService<RelayHousekeeping>();

	[Fact]
	public async Task TC_WA_37_Without_traffic_events_requests_uploads_and_idle_relays_go()
	{
		var clock = new ManualTimeProvider();
		var factory = new TessynWebFactory { Time = clock };
		factory.Set("TessynWeb:Delivery:MaxAttempts", "1");
		await using var two = await TwoAccounts.StartAsync(factory);
		Assert.Contains(factory.Services.GetServices<IHostedService>(), s => s is RelayHousekeeping);
		var alice = factory.RuntimeOf(two.Alice.Id);
		alice.Hub.PublishJson("content", "{}");
		alice.Delivery.Accept("r1", "session.send", null);
		var until = DateTime.UtcNow.AddSeconds(5);
		while (alice.Delivery.Find("r1")!.State != Constants.Delivery.StateFailed && DateTime.UtcNow < until)
			await Task.Delay(10);
		var blob = await factory.Services.GetRequiredService<BlobStore>().SaveAsync(two.Alice.Id, new MemoryStream([1]), 10, CancellationToken.None);

		Housekeeping(factory).RunOnce();
		Assert.Equal(1, Runtimes(factory).Count);

		clock.Advance(PastEverything);
		Housekeeping(factory).RunOnce();

		Assert.Equal(0, Runtimes(factory).Count);
		Assert.True(alice.Delivery.IsEmpty);
		Assert.True(alice.Hub.IsIdle);
		Assert.False(File.Exists(blob.Path));
	}

	[Fact]
	public async Task TC_WA_37_A_relay_in_use_stays_and_goes_once_it_is_free()
	{
		var clock = new ManualTimeProvider();
		await using var two = await TwoAccounts.StartAsync(new TessynWebFactory { Time = clock });
		var runtimes = Runtimes(two.Factory);
		var account = two.Factory.Accounts.Find(two.Alice.Id)!;

		// The moment between a request getting the relay and using it.
		var lease = runtimes.Lease(account);
		Housekeeping(two.Factory).RunOnce();
		Assert.Same(lease.Runtime, two.Factory.RuntimeOf(two.Alice.Id));
		lease.Dispose();
		lease.Dispose();
		Assert.Equal(0, lease.Runtime.Leases);

		var subscription = lease.Runtime.Hub.Subscribe(null);
		Housekeeping(two.Factory).RunOnce();
		Assert.Equal(1, runtimes.Count);
		lease.Runtime.Hub.Unsubscribe(subscription);

		var link = lease.Runtime.Hub.Connect("pc");
		clock.Advance(PastEverything);
		Housekeeping(two.Factory).RunOnce();
		Assert.Equal(1, runtimes.Count);

		lease.Runtime.Hub.Disconnect(link);
		clock.Advance(PastEverything);
		Housekeeping(two.Factory).RunOnce();
		Assert.Equal(0, runtimes.Count);
	}

	[Fact]
	public async Task TC_WA_39_A_browser_that_returns_after_the_relay_was_dropped_is_told_to_resync()
	{
		var clock = new ManualTimeProvider();
		await using var two = await TwoAccounts.StartAsync(new TessynWebFactory { Time = clock });
		var first = two.Factory.RuntimeOf(two.Alice.Id);
		var seen = first.Hub.PublishJson("seen", "{}");
		first.Hub.PublishJson("missed", "{}");
		clock.Advance(PastEverything);
		Housekeeping(two.Factory).RunOnce();

		await using var back = await TwoAccounts.EventsAsync(two.AliceBrowser, seen.ToString());
		var frame = await back.NextDataAsync();

		Assert.NotSame(first, two.Factory.RuntimeOf(two.Alice.Id));
		Assert.Contains(Constants.Notifications.Resync, frame.Data, StringComparison.Ordinal);
		Assert.True(long.Parse(frame.Id!) > seen + 1);
	}

	[Fact]
	public async Task TC_WA_39_A_browser_that_returns_after_a_restart_is_told_to_resync()
	{
		var clock = new ManualTimeProvider();
		using var before = new TessynWebFactory { Time = clock };
		using var oldBrowser = await before.CreateLoggedInBrowserAsync();
		var seen = before.AdministratorRuntime.Hub.PublishJson("seen", "{}");
		before.AdministratorRuntime.Hub.PublishJson("missed", "{}");

		clock.Advance(TimeSpan.FromSeconds(30));
		using var after = new TessynWebFactory { Time = clock }.SharingStateWith(before);
		using var browser = await after.CreateLoggedInBrowserAsync();
		var hub = after.AdministratorRuntime.Hub;
		// As many events as the browser had missed, so a sequence that started over would look complete.
		for (var i = 0; i < 5; i++)
			hub.PublishJson("new", "{}");

		await using var back = await TwoAccounts.EventsAsync(browser, seen.ToString());

		Assert.Contains(Constants.Notifications.Resync, (await back.NextDataAsync()).Data, StringComparison.Ordinal);
	}
}
