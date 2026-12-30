using System.Threading.Channels;

namespace Tessyn.Web.Link;

/// <summary>A browser's live subscription: frames to send first (status, resync, replay) then a live channel, limited in frames and in size.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class EventSubscription
{
	private readonly Channel<BrowserFrame> _live = Channel.CreateBounded<BrowserFrame>(
		new BoundedChannelOptions(Constants.Limits.SubscriberQueue) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
	// Not disposed: it has no timer, and ending may come from any thread at any time.
	private readonly CancellationTokenSource _ended = new();
	private long _waitingChars;

	public EventSubscription(long id, IReadOnlyList<BrowserFrame> initial)
	{
		Id = id;
		Initial = initial;
	}

	public long Id { get; }
	public IReadOnlyList<BrowserFrame> Initial { get; }
	public ChannelReader<BrowserFrame> Live => _live.Reader;

	/// <summary>Cancelled when the server ends this stream; it also stops a write that a stalled browser holds up.</summary>
	public CancellationToken Ended => _ended.Token;

	/// <summary>Returns false when the subscriber is too slow (too many frames or bytes waiting); the caller then ends it so the client reconnects and resumes.</summary>
	public bool TryPush(BrowserFrame frame)
	{
		if (Interlocked.Add(ref _waitingChars, frame.Data.Length) <= Constants.Limits.SubscriberQueueChars && _live.Writer.TryWrite(frame))
			return true;

		_live.Writer.TryComplete();
		return false;
	}

	/// <summary>A frame of <see cref="Live"/> has been written to the browser and no longer waits.</summary>
	public void Written(BrowserFrame frame)
	{
		Interlocked.Add(ref _waitingChars, -frame.Data.Length);
	}

	/// <summary>No more frames will come.</summary>
	public void Complete()
	{
		_live.Writer.TryComplete();
	}

	/// <summary>Ends the stream at once, dropping what still waits.</summary>
	public void End()
	{
		Complete();
		_ended.Cancel();
	}
}
