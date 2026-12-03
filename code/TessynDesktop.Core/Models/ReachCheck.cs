namespace TessynDesktop.Models;

/// <summary>The outcome of one orchestration check (FR.16.13): allowed, or refused with the exact text for the session.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ReachCheck
{
	private ReachCheck(ReachRefusal refusal, string? message)
	{
		Refusal = refusal;
		Message = message;
	}

	/// <summary>The one allowed outcome.</summary>
	public static ReachCheck Ok { get; } = new(ReachRefusal.None, null);

	public bool Allowed => Refusal == ReachRefusal.None;

	public ReachRefusal Refusal { get; }

	/// <summary>The exact refusal text; null when allowed.</summary>
	public string? Message { get; }

	/// <summary>A refusal with its text.</summary>
	public static ReachCheck Refuse(ReachRefusal refusal, string message) => new(refusal, message);
}
