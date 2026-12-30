using System.Threading.Channels;

namespace Tessyn.Web.Link;

/// <summary>One connected daemon stream: a queue of JSON-RPC request frames to write down the SSE response.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class DaemonLink
{
	// Bounded: a desktop that does not read must not collect requests without end. A full queue counts as offline.
	private readonly Channel<string> _frames = Channel.CreateBounded<string>(
		new BoundedChannelOptions(Constants.Limits.DaemonQueue) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

	public DaemonLink(string daemonName, DateTimeOffset since)
	{
		DaemonName = daemonName;
		Since = since;
	}

	public string DaemonName { get; }
	public DateTimeOffset Since { get; }
	public ChannelReader<string> Frames => _frames.Reader;

	public bool TryEnqueue(string frame)
	{
		return _frames.Writer.TryWrite(frame);
	}

	public void Complete()
	{
		_frames.Writer.TryComplete();
	}
}
