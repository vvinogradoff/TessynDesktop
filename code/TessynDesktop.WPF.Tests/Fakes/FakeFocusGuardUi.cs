using TessynDesktop.WPF.Services;

namespace TessynDesktop.WPF.Tests.Fakes;

/// <summary>An <see cref="IFocusGuardUi"/> that queues the UI work until the test runs it, in order (posted and deferred work alike).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class FakeFocusGuardUi : IFocusGuardUi
{
	private readonly Queue<Action> _queue = new();

	public int RestoreCount { get; private set; }

	public void Post(Action action) => _queue.Enqueue(action);

	public void Defer(Action action) => _queue.Enqueue(action);

	public void RestoreFocus() => RestoreCount++;

	/// <summary>Runs the queued work, and the work it queues, until nothing is left.</summary>
	public void RunAll()
	{
		while (_queue.TryDequeue(out var action))
			action();
	}
}
