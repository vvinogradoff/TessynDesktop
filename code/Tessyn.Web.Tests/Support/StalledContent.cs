using System.Net;
using System.Text;

namespace Tessyn.Web.Tests.Support;

/// <summary>A request body that sends its beginning and then stalls until it is released, like a slow or hostile sender.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class StalledContent : HttpContent
{
	private readonly byte[] _head;
	private readonly byte[] _tail;
	private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

	public StalledContent(string head, string tail, string contentType = Constants.ContentTypes.Json)
	{
		_head = Encoding.UTF8.GetBytes(head);
		_tail = Encoding.UTF8.GetBytes(tail);
		Headers.TryAddWithoutValidation("Content-Type", contentType);
	}

	public void Release() => _released.TrySetResult();

	protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
		SerializeToStreamAsync(stream, context, CancellationToken.None);

	protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
	{
		await stream.WriteAsync(_head, cancellationToken);
		await stream.FlushAsync(cancellationToken);
		await _released.Task.WaitAsync(cancellationToken);
		await stream.WriteAsync(_tail, cancellationToken);
	}

	protected override bool TryComputeLength(out long length)
	{
		length = 0;
		return false;
	}
}
