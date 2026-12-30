namespace Tessyn.Web.Link;

/// <summary>One slot of a <see cref="BodyGate"/>, given back once on dispose.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class BodySlot : IDisposable
{
	private SemaphoreSlim? _slots;

	public BodySlot(SemaphoreSlim slots)
	{
		_slots = slots;
	}

	public void Dispose()
	{
		Interlocked.Exchange(ref _slots, null)?.Release();
	}
}
