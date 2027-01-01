using System.Threading.Channels;

namespace Tessyn.Web.Link;

/// <summary>One connected daemon stream: a queue of JSON-RPC request frames to write down the SSE response.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class DaemonLink
{
	// Bounded: a desktop that does not read must not collect requests without end. A full queue counts as offline.
	private readonly Channel<string> _frames = Channel.CreateBounded<string>(
		new BoundedChannelOptions(Constants.Limits.DaemonQueue) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
	private long _waitingChars;

	public DaemonLink(string daemonName, DateTimeOffset since)
	{
		DaemonName = daemonName;
		Since = since;
	}

	public string DaemonName { get; }
	public DateTimeOffset Since { get; }
	public ChannelReader<string> Frames => _frames.Reader;

	/// <summary>False when too many frames or too many characters already wait, or the link has ended.</summary>
	public bool TryEnqueue(string frame)
	{
		if (Interlocked.Add(ref _waitingChars, frame.Length) <= Constants.Limits.DaemonQueueChars && _frames.Writer.TryWrite(frame))
			return true;

		Interlocked.Add(ref _waitingChars, -frame.Length);
		return false;
	}

	/// <summary>A frame of <see cref="Frames"/> has been written to the desktop and no longer waits.</summary>
	public void Written(string frame)
	{
		Interlocked.Add(ref _waitingChars, -frame.Length);
	}

	public void Complete()
	{
		_frames.Writer.TryComplete();
	}
}
