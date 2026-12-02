using System;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <remarks>Created by Claude</remarks>
public sealed class RequestOutcomeCacheTests
{
	private static JsonNode Outcome(int n) => new JsonObject { ["result"] = n };

	[Fact]
	public async Task Entries_expire_after_the_retention_and_the_call_runs_again()
	{
		var time = new ManualTime();
		var cache = new RequestOutcomeCache(time, TimeSpan.FromMinutes(15), 500);
		var runs = 0;

		await cache.RunAsync("k", () => Task.FromResult(Outcome(++runs)), default);
		await cache.RunAsync("k", () => Task.FromResult(Outcome(++runs)), default);
		time.Advance(TimeSpan.FromMinutes(16));
		await cache.RunAsync("k", () => Task.FromResult(Outcome(++runs)), default);

		Assert.Equal(2, runs);
	}

	[Fact]
	public async Task The_cache_is_bounded_and_drops_the_oldest_finished_entries_first()
	{
		var time = new ManualTime();
		var cache = new RequestOutcomeCache(time, TimeSpan.FromHours(1), 3);
		var runs = 0;

		foreach (var key in new[] { "a", "b", "c", "d" })
		{
			await cache.RunAsync(key, () => Task.FromResult(Outcome(++runs)), default);
			time.Advance(TimeSpan.FromSeconds(1));
		}

		Assert.True(cache.Count <= 3);
		await cache.RunAsync("d", () => Task.FromResult(Outcome(++runs)), default);   // the newest is still remembered
		Assert.Equal(4, runs);
		await cache.RunAsync("a", () => Task.FromResult(Outcome(++runs)), default);   // the oldest was dropped
		Assert.Equal(5, runs);
	}

	private sealed class ManualTime : TimeProvider
	{
		private DateTimeOffset _now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

		public override DateTimeOffset GetUtcNow() => _now;

		public void Advance(TimeSpan by) => _now += by;
	}
}