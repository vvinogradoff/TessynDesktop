namespace Tessyn.Web.Tests.Support;

/// <summary>A clock that only moves when told to, and whose timers fire as it moves past them (for waits such as mail retries and the hourly purge).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class SteppedTimeProvider : TimeProvider
{
	private readonly object _lock = new();
	private readonly List<Alarm> _alarms = [];
	private DateTimeOffset _now = DateTimeOffset.UtcNow;

	public override DateTimeOffset GetUtcNow()
	{
		lock (_lock)
			return _now;
	}

	public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
	{
		var alarm = new Alarm(this, callback, state);
		lock (_lock)
			_alarms.Add(alarm);

		alarm.Change(dueTime, period);
		return alarm;
	}

	/// <summary>True while something waits once for exactly this long. A timer that repeats, such as the housekeeping's, does not count.</summary>
	public bool IsWaiting(TimeSpan length)
	{
		lock (_lock)
			return _alarms.Any(a => a.Due is not null && a.Length == length && a.Period == Timeout.InfiniteTimeSpan);
	}

	public void Advance(TimeSpan by)
	{
		List<Alarm> due;
		lock (_lock)
		{
			_now += by;
			due = _alarms.Where(a => a.Due <= _now).ToList();
			foreach (var alarm in due)
				alarm.Due = alarm.Period == Timeout.InfiniteTimeSpan ? null : _now + alarm.Period;
		}

		foreach (var alarm in due)
			alarm.Fire();
	}

	private sealed class Alarm : ITimer
	{
		private readonly SteppedTimeProvider _owner;
		private readonly TimerCallback _callback;
		private readonly object? _state;

		public Alarm(SteppedTimeProvider owner, TimerCallback callback, object? state)
		{
			_owner = owner;
			_callback = callback;
			_state = state;
		}

		public DateTimeOffset? Due { get; set; }
		public TimeSpan Length { get; private set; }
		public TimeSpan Period { get; private set; }

		public void Fire()
		{
			_callback(_state);
		}

		public bool Change(TimeSpan dueTime, TimeSpan period)
		{
			lock (_owner._lock)
			{
				Length = dueTime;
				Period = period;
				Due = dueTime == Timeout.InfiniteTimeSpan ? null : _owner._now + dueTime;
			}

			return true;
		}

		public void Dispose()
		{
			lock (_owner._lock)
				_owner._alarms.Remove(this);
		}

		public ValueTask DisposeAsync()
		{
			Dispose();
			return ValueTask.CompletedTask;
		}
	}
}
