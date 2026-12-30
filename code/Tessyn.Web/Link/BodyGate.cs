namespace Tessyn.Web.Link;

/// <summary>
/// Bounds how many request bodies of one account are read and parsed at the same time, so that many large ones at once cannot fill the memory.
/// Further ones wait, unread; nothing is refused.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class BodyGate
{
	// Not disposed: it has no wait handle, and a request may still leave it after the relay was forgotten.
	private readonly SemaphoreSlim _slots;

	public BodyGate(int slots)
	{
		_slots = new SemaphoreSlim(slots, slots);
	}

	/// <summary>Slots nobody holds now.</summary>
	public int Free => _slots.CurrentCount;

	/// <summary>Waits for a slot; disposing the result gives it back.</summary>
	public async Task<BodySlot> EnterAsync(CancellationToken cancellationToken)
	{
		await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
		return new BodySlot(_slots);
	}
}
