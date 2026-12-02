using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace TessynDesktop.Services;

/// <summary>
/// Bounded memory of the recent outcomes of idempotent relay calls, keyed by method and client request id. A repeat of a
/// key returns the first outcome (or waits for the one still running) instead of executing again, so the relay may retry
/// a delivery freely. An execution cut short by its caller's cancellation (the link dropped) is forgotten, not cached,
/// so the retry runs it for real.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class RequestOutcomeCache
{
	private readonly object _gate = new();
	private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
	private readonly TimeProvider _time;
	private readonly TimeSpan _retention;
	private readonly int _maxEntries;

	public RequestOutcomeCache(TimeProvider? time = null, TimeSpan? retention = null, int? maxEntries = null)
	{
		_time = time ?? TimeProvider.System;
		_retention = retention ?? Constants.Remote.Idempotency.Retention;
		_maxEntries = maxEntries ?? Constants.Remote.Idempotency.MaxEntries;
	}

	/// <summary>Number of remembered outcomes (finished or running).</summary>
	public int Count
	{
		get
		{
			lock (_gate)
				return _entries.Count;
		}
	}

	/// <summary>Runs <paramref name="execute"/> once per <paramref name="key"/>; later callers share its outcome.</summary>
	public async Task<JsonNode> RunAsync(string key, Func<Task<JsonNode>> execute, CancellationToken ct)
	{
		Entry entry;
		var owner = false;
		lock (_gate)
		{
			Sweep();
			if (!_entries.TryGetValue(key, out entry!))
			{
				entry = new Entry(_time.GetUtcNow());
				_entries[key] = entry;
				owner = true;
			}
		}

		if (!owner)
			return await entry.Completion.Task.WaitAsync(ct).ConfigureAwait(false);

		try
		{
			var outcome = await execute().ConfigureAwait(false);
			if (ct.IsCancellationRequested)
				Forget(key, entry);
			entry.Completion.TrySetResult(outcome);
			return outcome;
		}
		catch (Exception ex)
		{
			Forget(key, entry);
			entry.Completion.TrySetException(ex);
			throw;
		}
	}

	private void Forget(string key, Entry entry)
	{
		lock (_gate)
		{
			if (_entries.TryGetValue(key, out var current) && ReferenceEquals(current, entry))
				_entries.Remove(key);
		}
	}

	private void Sweep()
	{
		var now = _time.GetUtcNow();
		foreach (var key in _entries.Where(e => e.Value.Completion.Task.IsCompleted && now - e.Value.At > _retention).Select(e => e.Key).ToList())
			_entries.Remove(key);

		if (_entries.Count < _maxEntries)
			return;

		var excess = _entries.Count - _maxEntries + 1;
		foreach (var key in _entries.Where(e => e.Value.Completion.Task.IsCompleted).OrderBy(e => e.Value.At).Take(excess).Select(e => e.Key).ToList())
			_entries.Remove(key);
	}

	private sealed class Entry(DateTimeOffset at)
	{
		public DateTimeOffset At { get; } = at;

		public TaskCompletionSource<JsonNode> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
	}
}
