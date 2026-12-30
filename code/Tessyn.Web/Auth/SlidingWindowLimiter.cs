namespace Tessyn.Web.Auth;

/// <summary>Counts events per key inside a sliding window and refuses the one that would exceed the limit. In memory: a restart starts over.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class SlidingWindowLimiter
{
	private readonly TimeProvider _time;
	private readonly object _lock = new();
	private readonly Dictionary<string, List<DateTimeOffset>> _events = new(StringComparer.Ordinal);
	private TimeSpan _longestWindow;
	private DateTimeOffset _lastSweep;

	public SlidingWindowLimiter(TimeProvider time)
	{
		_time = time;
		_lastSweep = time.GetUtcNow();
	}

	/// <summary>Records one event and returns true; false, with the wait until there is room again, when the limit is reached.</summary>
	public bool TryTake(string key, int limit, TimeSpan window, out TimeSpan retryAfter)
	{
		lock (_lock)
		{
			var now = _time.GetUtcNow();
			Sweep(now, window);
			retryAfter = TimeSpan.Zero;

			if (!_events.TryGetValue(key, out var list))
				list = [];

			list.RemoveAll(at => now - at >= window);
			if (list.Count >= limit)
			{
				retryAfter = list.Count == 0 ? window : list[list.Count - limit] + window - now;
				return false;
			}

			list.Add(now);
			_events[key] = list;
			return true;
		}
	}

	/// <summary>Takes back the latest event of a key: what it was taken for did not happen.</summary>
	public void Return(string key)
	{
		lock (_lock)
		{
			if (_events.TryGetValue(key, out var list) && list.Count > 0)
				list.RemoveAt(list.Count - 1);
		}
	}

	private void Sweep(DateTimeOffset now, TimeSpan window)
	{
		if (window > _longestWindow)
			_longestWindow = window;

		if (now - _lastSweep < TimeSpan.FromMinutes(Constants.Limits.ThrottleSweepMinutes))
			return;

		_lastSweep = now;
		foreach (var key in _events.Keys.ToList())
		{
			_events[key].RemoveAll(at => now - at >= _longestWindow);
			if (_events[key].Count == 0)
				_events.Remove(key);
		}
	}
}
