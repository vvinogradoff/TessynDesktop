using System.Diagnostics;

namespace Tessyn.Web.Tests.Support;

/// <summary>
/// The real clock, with a way to run something at the moment a chosen method reads it. That puts a sign-out or a new token exactly
/// between an endpoint's authentication and its second check, instead of hoping for the timing.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class HookTimeProvider : TimeProvider
{
	private Action? _action;
	private Type? _type;
	private string? _method;

	public bool Fired { get; private set; }

	/// <summary>Runs <paramref name="action"/> once, inside the next call of <paramref name="method"/> that asks for the time.</summary>
	public void RunInside(Type type, string method, Action action)
	{
		_type = type;
		_method = method;
		Fired = false;
		_action = action;
	}

	public override DateTimeOffset GetUtcNow()
	{
		if (_action is { } action && new StackTrace().GetFrames().Any(f => f.GetMethod() is { } m && m.DeclaringType == _type && m.Name == _method))
		{
			_action = null;
			Fired = true;
			action();
		}

		return DateTimeOffset.UtcNow;
	}
}
