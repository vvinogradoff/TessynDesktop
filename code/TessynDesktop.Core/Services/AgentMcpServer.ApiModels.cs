using System;
using System.Linq;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Services;

/// <summary>
/// API models in the orchestration tools (FR.34.22): <c>spawn_session</c>, <c>orchestrate_parallel</c>, <c>orchestrate_pipeline</c>,
/// <c>set_session_model</c> and <c>create_session</c> accept an <c>api:</c> id. An id the registry does not know is refused with the list of API
/// models, a model whose key is not stored with the missing-key message; the refusal comes before any session is created. The tier check is the
/// resolver's (FR.34.20). Created by Claude.
/// </summary>
public sealed partial class AgentMcpServer
{
	private readonly IApiModelRegistry? _apiModels;

	/// <summary>FR.34.22: refuses an unknown <c>api:</c> id and a model whose key is missing. Any other id passes through unchanged.</summary>
	private void ValidateApiModel(string? model)
	{
		if (!ApiModelIds.IsApiModelId(model) || _apiModels is null)
			return;

		var definition = _apiModels.Find(model);
		if (definition is null)
			throw new McpToolException(UnknownApiModelMessage(model!, _apiModels));

		if (!_apiModels.HasKey(definition))
			throw new McpToolException(string.Format(Constants.ApiModels.MissingKeyAtCallMessageFormat, definition.DisplayName, definition.ApiKeyName));
	}

	/// <summary>The error of an unknown API model: the id and the API models (<c>api:&lt;slug&gt; (Display name)</c>, the first 12, then <c>(+N more)</c>).</summary>
	private static string UnknownApiModelMessage(string model, IApiModelRegistry registry)
	{
		var all = registry.GetAll();
		if (all.Count == 0)
			return string.Format(Constants.ApiModels.UnknownModelNoneDefinedMessageFormat, model);

		var shown = all.Take(Constants.ApiModels.MaxListedModels)
			.Select(m => string.Format(Constants.ApiModels.UnknownModelListEntryFormat, m.Id, m.DisplayName));
		var list = string.Join(Constants.ApiModels.UnknownModelListSeparator, shown);
		if (all.Count > Constants.ApiModels.MaxListedModels)
			list += " " + string.Format(Constants.ApiModels.UnknownModelMoreFormat, all.Count - Constants.ApiModels.MaxListedModels);

		return string.Format(Constants.ApiModels.UnknownModelMessageFormat, model, list);
	}
}
