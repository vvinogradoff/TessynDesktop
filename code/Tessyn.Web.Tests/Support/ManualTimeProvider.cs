namespace Tessyn.Web.Tests.Support;

/// <summary>
/// A clock that only moves when told to. It starts at the real current time, not a fixed date: the server stamps cookies with Expires from this
/// clock and the test client's CookieContainer judges them by the real clock, so a fixed start date turns every cookie into an already-expired one
/// once the real date passes it.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ManualTimeProvider : TimeProvider
{
	private DateTimeOffset _now = DateTimeOffset.UtcNow;

	public override DateTimeOffset GetUtcNow() => _now;

	public void Advance(TimeSpan by)
	{
		_now += by;
	}
}
