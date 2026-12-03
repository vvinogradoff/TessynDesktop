namespace TessynDesktop.Services;

/// <summary>Which engines can run here, FR.33.21's state table.</summary>
public enum EngineFallbackMode
{
	/// <summary>The Claude CLI is found: nothing changes.</summary>
	Normal,

	/// <summary>No Claude CLI, Codex found with GPT models: <c>default</c> runs the default GPT model.</summary>
	CodexDefault,

	/// <summary>No Claude CLI, Codex found, no GPT models (not signed in).</summary>
	NeedsCodexSignIn,

	/// <summary>Neither CLI is found.</summary>
	NoEngine,
}

/// <summary>The state with what it needs: the default GPT model of <see cref="EngineFallbackMode.CodexDefault"/>.</summary>
/// <param name="Mode">The state.</param>
/// <param name="DefaultGptModelId">The catalog's default GPT model; set in <see cref="EngineFallbackMode.CodexDefault"/> only.</param>
/// <remarks>Created by Claude</remarks>
public sealed record EngineFallbackModel(EngineFallbackMode Mode, string? DefaultGptModelId = null)
{
	public static EngineFallbackModel Normal { get; } = new(EngineFallbackMode.Normal);

	/// <summary>The setup message of a send that cannot run (FR.33.21), else null.</summary>
	public string? SetupMessage => Mode switch
	{
		EngineFallbackMode.NoEngine => Constants.SessionEngines.Texts.NoEngine,
		EngineFallbackMode.NeedsCodexSignIn => Constants.SessionEngines.Texts.CodexNotSignedIn,
		_ => null,
	};
}
