using System;
using Xunit;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>The in-memory registry of running turns' models (FR.16.10), including two turns on one node.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnModelRegistryTests
{
	private readonly TessynDesktop.Services.TurnModelRegistry _registry = new();

	[Fact]
	public void A_tracked_turn_is_running_until_disposed_and_null_means_default()
	{
		Assert.False(_registry.TryGetRunning("n", out _));

		var turn = _registry.Track("n", null);
		Assert.True(_registry.TryGetRunning("n", out var model));
		Assert.Null(model);

		turn.Dispose();
		Assert.False(_registry.TryGetRunning("n", out _));
	}

	[Fact]
	public void Overlapping_turns_each_keep_their_own_entry_and_the_most_recent_live_one_wins()
	{
		var first  = _registry.Track("n", "claude-opus-5-5");
		var second = _registry.Track("n", "api:kimi-k3");

		Assert.True(_registry.TryGetRunning("n", out var model));
		Assert.Equal("api:kimi-k3", model);

		// The older turn ending removes only its own entry.
		first.Dispose();
		Assert.True(_registry.TryGetRunning("n", out model));
		Assert.Equal("api:kimi-k3", model);

		second.Dispose();
		Assert.False(_registry.TryGetRunning("n", out _));
	}

	[Fact]
	public void The_newer_turn_ending_first_hands_back_to_the_older_one()
	{
		var first  = _registry.Track("n", "claude-opus-5-5");
		var second = _registry.Track("n", "gpt-x-sol");

		second.Dispose();
		Assert.True(_registry.TryGetRunning("n", out var model));
		Assert.Equal("claude-opus-5-5", model);

		first.Dispose();
		Assert.False(_registry.TryGetRunning("n", out _));
	}

	[Fact]
	public void Disposing_twice_removes_nothing_else()
	{
		var first  = _registry.Track("n", "claude-opus-5-5");
		var second = _registry.Track("n", "claude-opus-5-5"); // the same model id: a distinct entry all the same

		second.Dispose();
		second.Dispose();
		second.Dispose();

		Assert.True(_registry.TryGetRunning("n", out _));
		first.Dispose();
		first.Dispose();
		Assert.False(_registry.TryGetRunning("n", out _));
	}

	[Fact]
	public void Nodes_are_independent()
	{
		using var a = _registry.Track("a", "claude-opus-5-5");
		using var b = _registry.Track("b", "gpt-x-sol");

		Assert.True(_registry.TryGetRunning("a", out var ma));
		Assert.True(_registry.TryGetRunning("b", out var mb));
		Assert.Equal("claude-opus-5-5", ma);
		Assert.Equal("gpt-x-sol", mb);
		Assert.False(_registry.TryGetRunning("c", out _));
	}

	[Fact]
	public void Concurrent_track_and_dispose_leave_nothing_behind()
	{
		System.Threading.Tasks.Parallel.For(0, 500, i =>
		{
			using var t = _registry.Track("n", "m" + i);
			_registry.TryGetRunning("n", out _);
		});
		Assert.False(_registry.TryGetRunning("n", out _));
	}
}
