namespace TessynDesktop.Services;

/// <summary>Whether the Claude CLI configured as <c>ClaudePath</c> can be started (FR.33.21).</summary>
/// <remarks>Created by Claude</remarks>
public interface IClaudeCliAvailability
{
	/// <summary>
	/// True when the CLI is found. Cheap: file lookups only, cached for <see cref="Constants.ClaudeCli.ProbeCacheSeconds"/> seconds per configured
	/// path, so a changed <c>ClaudePath</c> is seen at once and an install within the cache time.
	/// </summary>
	bool IsAvailable();
}
