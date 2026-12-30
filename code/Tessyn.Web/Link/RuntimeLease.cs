namespace Tessyn.Web.Link;

/// <summary>Holds an account's relay for the time of a request, so the housekeeping does not remove it while it is being used.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class RuntimeLease : IDisposable
{
	private Action? _release;

	public RuntimeLease(AccountRuntime runtime, Action release)
	{
		Runtime = runtime;
		_release = release;
	}

	public AccountRuntime Runtime { get; }

	public void Dispose()
	{
		Interlocked.Exchange(ref _release, null)?.Invoke();
	}
}
