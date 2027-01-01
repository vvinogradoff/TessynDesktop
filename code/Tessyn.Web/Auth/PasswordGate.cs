using Microsoft.Extensions.Options;
using Tessyn.Web.Options;

namespace Tessyn.Web.Auth;

/// <summary>Lets only a few password hashings run at once: each costs a lot of processor time, and anybody can ask for one.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class PasswordGate
{
	private readonly SemaphoreSlim _slots;
	private readonly TimeSpan _wait;

	public PasswordGate(IOptions<TessynWebOptions> options)
	{
		var throttle = options.Value.Auth.Throttle;
		_slots = new SemaphoreSlim(Math.Max(1, throttle.ConcurrentPasswordChecks));
		_wait = TimeSpan.FromSeconds(throttle.PasswordCheckWaitSeconds);
	}

	/// <summary>A slot to dispose after hashing, or null when none became free in time.</summary>
	public async Task<IDisposable?> TryEnterAsync(CancellationToken cancellation)
	{
		return await _slots.WaitAsync(_wait, cancellation) ? new Slot(_slots) : null;
	}

	private sealed class Slot : IDisposable
	{
		private SemaphoreSlim? _slots;

		public Slot(SemaphoreSlim slots)
		{
			_slots = slots;
		}

		public void Dispose()
		{
			Interlocked.Exchange(ref _slots, null)?.Release();
		}
	}
}
