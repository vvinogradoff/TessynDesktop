using System;
using System.Linq;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Services;

/// <inheritdoc cref="IModelRouteResolver" />
/// <remarks>
/// Never reads a key value: for an API model it only asks <see cref="IApiModelRegistry.HasKey"/>. Created by Claude.
/// </remarks>
public sealed class ModelRouteResolver : IModelRouteResolver
{
	private readonly IAppSettingsService _appSettings;
	private readonly IClaudeModelService? _models;
	private readonly IApiModelRegistry? _registry;
	private readonly Lazy<IAgentMcpServer>? _listener;

	/// <param name="appSettings">The Ollama base URL.</param>
	/// <param name="models">The catalog, for an id the caller has no entry for. Optional.</param>
	/// <param name="registry">The API models. Without it every <c>api:</c> id counts as gone.</param>
	/// <param name="listener">The loopback listener that hosts the gateway (read lazily: it depends on the turn service). Without it the listener is not checked.</param>
	public ModelRouteResolver(
		IAppSettingsService appSettings,
		IClaudeModelService? models = null,
		IApiModelRegistry? registry = null,
		Lazy<IAgentMcpServer>? listener = null)
	{
		_appSettings = appSettings;
		_models      = models;
		_registry    = registry;
		_listener    = listener;
	}

	/// <inheritdoc />
	public ModelRouteResolution Resolve(string? modelId, ClaudeModelInfo? knownInfo = null)
	{
		if (ApiModelIds.IsApiModelId(modelId))
			return ResolveApi(modelId!, knownInfo);

		var info = knownInfo ?? FindInCatalog(modelId);
		if (info?.Provider == ModelProvider.Ollama)
			return new ModelRouteResolution(ModelRoute.ForOllama(_appSettings.Settings.OllamaBaseUrl), info, DisableTools: !info.SupportsTools);

		return new ModelRouteResolution(ModelRoute.Anthropic, info, DisableTools: false);
	}

	private ModelRouteResolution ResolveApi(string modelId, ClaudeModelInfo? knownInfo)
	{
		var model = _registry?.Find(modelId);
		if (model == null)
			return Refused(string.Format(Constants.ApiModels.MissingModelMessageFormat, modelId), knownInfo);

		if (!_registry!.HasKey(model))
			return Refused(string.Format(Constants.ApiModels.MissingKeyMessageFormat, model.DisplayName, model.ApiKeyName), knownInfo);

		if (_listener != null && _listener.Value.Port <= 0)
			return Refused(Constants.ApiModels.ListenerDownMessage, knownInfo);

		// An API model has no tool-incapable gate (FR.34.10): it always runs with tools.
		return new ModelRouteResolution(ModelRoute.ForApi(model), knownInfo ?? FindInCatalog(modelId), DisableTools: false);
	}

	private static ModelRouteResolution Refused(string error, ClaudeModelInfo? info) => new(null, info, false, error);

	private ClaudeModelInfo? FindInCatalog(string? modelId) =>
		string.IsNullOrEmpty(modelId)
			? null
			: _models?.GetCachedModels().FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));
}
