namespace TessynDesktop;

/// <remarks>Created by Claude</remarks>
public static partial class Constants
{
	/// <summary>Catalog, picker and orchestration texts of API models (FR.34.9, FR.34.22). The gateway and key constants are in <see cref="ApiModels"/>.</summary>
	public static class ApiCatalog
	{
		/// <summary>FR.34.22: the sentence the descriptions of <c>spawn_session</c>, <c>orchestrate_parallel</c>, <c>orchestrate_pipeline</c>, <c>set_session_model</c> and <c>create_session</c> add (the leading space joins it to the sentence before).</summary>
		public const string ToolDescription = " API models (ids starting with api:, from list_models) run through the Claude Code CLI on a hosted provider and bill the user's provider key.";

		/// <summary>Input modality of a model without vision (FR.34.9).</summary>
		public const string TextModality = "text";
	}
}
