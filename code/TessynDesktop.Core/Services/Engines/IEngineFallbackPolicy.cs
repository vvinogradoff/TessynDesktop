namespace TessynDesktop.Services;

/// <summary>
/// What runs when the Claude CLI is not installed (FR.33.21, FR.12.37): the default GPT model on Codex, or a clear setup message. Read at the
/// moment a turn resolves or the catalog is built, never stored.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface IEngineFallbackPolicy
{
	/// <summary>The current state. Cheap (file lookups, cached).</summary>
	EngineFallbackModel Get();
}
