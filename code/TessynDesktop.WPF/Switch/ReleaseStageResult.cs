namespace TessynDesktop.WPF.Switch;

/// <summary>What staging a release did: the unpacked folder, or why it failed (the sentence the banner shows).</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ReleaseStageResult(string? Staging, string? Reason)
{
	public bool Succeeded => Staging != null;

	public static ReleaseStageResult Ok(string staging) => new(staging, null);

	public static ReleaseStageResult Failed(string reason) => new(null, reason);
}
