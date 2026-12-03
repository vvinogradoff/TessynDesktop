namespace TessynDesktop.Models;

/// <summary>Why a worker model was refused (FR.16.13), in the order of the checks.</summary>
/// <remarks>Created by Claude</remarks>
public enum ReachRefusal
{
	/// <summary>Not refused.</summary>
	None,

	/// <summary>No model, a blank one or <c>default</c> (FR.16.11).</summary>
	ModelMissing,

	/// <summary>A local model that is not in the Ollama list (FR.16.12).</summary>
	LocalUnavailable,

	/// <summary>An id in no catalog, for a caller that is not on Claude (FR.16.13).</summary>
	Unknown,

	/// <summary>The reach table does not allow the target domain (FR.16.8).</summary>
	Domain,

	/// <summary>The tier rule (FR.16.2).</summary>
	Tier,
}
