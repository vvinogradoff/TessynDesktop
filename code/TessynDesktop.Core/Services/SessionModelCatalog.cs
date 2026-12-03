using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TessynDesktop.Codex;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Services;

/// <inheritdoc cref="ISessionModelCatalog" />
/// <remarks>
/// Stateless over the two sources: <see cref="IClaudeModelService"/> (Anthropic and Ollama, tagged <c>claude</c>) and <see cref="ICodexModelCatalog"/>
/// (tagged <c>codex</c>, provider OpenAI). Created by Claude.
/// </remarks>
public sealed partial class SessionModelCatalog : ISessionModelCatalog
{
	private readonly IClaudeModelService _claude;
	private readonly ICodexModelCatalog? _codex;

	private readonly IApiModelRegistry? _apiModels;

	public SessionModelCatalog(IClaudeModelService claude, ICodexModelCatalog? codex = null, IApiModelRegistry? apiModels = null)
	{
		_claude    = claude;
		_codex     = codex;
		_apiModels = apiModels;
	}

	/// <inheritdoc />
	public ModelDomain DomainOf(string? modelId)
	{
		// Default and no model are Claude here. FR.33.21's Codex default state is the caller's concern: the orchestration policy resolves
		// default like a turn before calling this (the fallback policy depends on this catalog, so it cannot be read here).
		if (string.IsNullOrWhiteSpace(modelId) || string.Equals(modelId, Constants.Remote.DefaultOptionId, StringComparison.OrdinalIgnoreCase))
			return ModelDomain.Claude;

		if (ApiModelIds.IsApiModelId(modelId))
		{
			return _apiModels?.Find(modelId) is { } api
				? ModelDomain.Api(ApiEndpointResolver.Host(api.EndpointUrl), api.ApiKeyName)
				: ModelDomain.ApiUnregistered;
		}

		if (IsGpt(modelId))
			return ModelDomain.Gpt;

		var cached = _claude.GetCachedModels();
		if (cached.Any(m => m.Provider == ModelProvider.Ollama && string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase)))
			return ModelDomain.Local;

		if (cached.Any(m => m.Provider == ModelProvider.Anthropic
				&& (string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase) || (!string.IsNullOrEmpty(m.Alias) && string.Equals(m.Alias, modelId, StringComparison.OrdinalIgnoreCase)))))
			return ModelDomain.Claude;

		if (LooksLikeGpt(modelId))
			return ModelDomain.Gpt;

		return HasOllamaTag(modelId) ? ModelDomain.LocalUnavailable : ModelDomain.Claude;
	}

	/// <summary><c>name:tag</c> with both parts present (FR.16.7); an <c>api:</c> id was handled before.</summary>
	private static bool HasOllamaTag(string modelId)
	{
		var colon = modelId.IndexOf(':');
		return colon > 0 && colon < modelId.Length - 1;
	}

	/// <inheritdoc />
	public bool IsGptCatalogLoaded => _codex is { IsLoaded: true, Models.Count: > 0 };

	/// <inheritdoc />
	public string? GptHintLine => (_codex?.Models.Count ?? 0) == 0 ? Constants.Codex.Catalog.SignInHint : null;

	/// <inheritdoc />
	public IReadOnlyList<SessionModelEntryModel> GetModels()
	{
		var claude = _claude.GetCachedModels();
		var gpt    = (_codex?.Models ?? []).Select(Gpt);
		// Default order of the pickers (FR.34.9): Claude, GPT, Local, API.
		return claude.Where(m => m.Provider is not (ModelProvider.Ollama or ModelProvider.Api)).Select(Claude)
			.Concat(gpt)
			.Concat(claude.Where(m => m.Provider == ModelProvider.Ollama).Select(Claude))
			.Concat(claude.Where(m => m.Provider == ModelProvider.Api).Select(Claude))
			.ToList();
	}

	/// <inheritdoc />
	public SessionModelEntryModel? Find(string? modelId)
	{
		if (string.IsNullOrWhiteSpace(modelId) || string.Equals(modelId, Constants.Remote.DefaultOptionId, StringComparison.OrdinalIgnoreCase))
			return null;

		if (!ApiModelIds.IsApiModelId(modelId) && _codex?.Find(modelId) is { } gpt)
			return Gpt(gpt);

		var claude = _claude.GetCachedModels().FirstOrDefault(m =>
			string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase) || (!string.IsNullOrEmpty(m.Alias) && string.Equals(m.Alias, modelId, StringComparison.OrdinalIgnoreCase)));
		return claude is null ? null : Claude(claude);
	}

	/// <inheritdoc />
	public string? StatusBarModelLabel(string? modelId) =>
		_codex?.Find(modelId) is { } gpt ? string.Format(Constants.Codex.Usage.ModelLabelFormat, gpt.DisplayName) : null;

	/// <inheritdoc />
	public bool IsGpt(string? modelId) => !ApiModelIds.IsApiModelId(modelId) && _codex?.Find(modelId) is not null;

	/// <inheritdoc />
	public bool LooksLikeGpt(string? modelId) =>
		!string.IsNullOrWhiteSpace(modelId)
		&& !ApiModelIds.IsApiModelId(modelId)   // FR.34.9: an API id is never a GPT model, whatever follows the prefix
		&& (modelId.StartsWith(Constants.Codex.Catalog.GptPrefix, StringComparison.OrdinalIgnoreCase) || OSeriesPattern().IsMatch(modelId))
		&& !IsClaudeCatalogModel(modelId);

	/// <summary>
	/// FR.33.15: catalog membership comes first. An id of the Anthropic or Ollama list (for example the local <c>gpt-oss:20b</c>) is a model of
	/// the Claude engine, never a GPT one, whatever it looks like.
	/// </summary>
	private bool IsClaudeCatalogModel(string modelId) =>
		_claude.GetCachedModels().Any(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));

	/// <inheritdoc />
	public IReadOnlyList<ModelEffortOptionModel> EffortsFor(string? modelId) =>
		!ApiModelIds.IsApiModelId(modelId) && _codex?.Find(modelId) is { } gpt ? gpt.Efforts : EffortsOfClaudeModel(modelId);

	/// <summary>The Claude list, or none for an API model whose definition turns reasoning off (FR.34.9).</summary>
	private IReadOnlyList<ModelEffortOptionModel> EffortsOfClaudeModel(string? modelId) =>
		ApiModelIds.IsApiModelId(modelId) && Find(modelId)?.Claude is { SupportsReasoning: false } ? [] : ClaudeEfforts();

	/// <inheritdoc />
	public string? EffectiveEffort(string? modelId, string? effort)
	{
		if (string.IsNullOrWhiteSpace(effort) || string.Equals(effort, Constants.Remote.DefaultOptionId, StringComparison.OrdinalIgnoreCase))
			return null;

		var offered = EffortsFor(modelId).FirstOrDefault(e => string.Equals(e.Effort, effort, StringComparison.OrdinalIgnoreCase));
		return offered?.Effort;
	}

	/// <inheritdoc />
	public string ListGptModels()
	{
		var ids = (_codex?.Models ?? []).Select(m => m.Id).ToList();
		if (ids.Count == 0)
			return Constants.Codex.Catalog.NoGptModels;

		var listed = string.Join(", ", ids.Take(Constants.Codex.Catalog.MaxListed));
		return ids.Count > Constants.Codex.Catalog.MaxListed
			? listed + string.Format(Constants.Codex.Catalog.MoreFormat, ids.Count - Constants.Codex.Catalog.MaxListed)
			: listed;
	}

	private SessionModelEntryModel Claude(ClaudeModelInfo model) =>
		model.Provider == ModelProvider.Api
			? new(model.Id, model.DisplayName, Constants.SessionEngines.Claude, model.Provider, model.SupportsReasoning ? ClaudeEfforts() : [], null, false,
				model.SupportsVision ? Constants.Codex.Catalog.DefaultInputModalities : TextOnlyModalities, null, model)
			: new(model.Id, model.DisplayName, Constants.SessionEngines.Claude, model.Provider, ClaudeEfforts(), null, false,
				Constants.Codex.Catalog.DefaultInputModalities, null, model);

	private static readonly string[] TextOnlyModalities = [Constants.ApiCatalog.TextModality];

	private SessionModelEntryModel Gpt(CodexCatalogModel model) =>
		new(model.Id, model.DisplayName, Constants.SessionEngines.Codex, ModelProvider.OpenAI, model.Efforts, model.DefaultEffort, model.IsDefault,
			model.InputModalities, model.Upgrade, null);

	/// <summary>The Claude efforts (FR.12.12) without Default.</summary>
	private IReadOnlyList<ModelEffortOptionModel> ClaudeEfforts() =>
		[.. Constants.Remote.Efforts.Where(e => e != Constants.Remote.DefaultOptionId).Select(e => new ModelEffortOptionModel(e, null))];

	/// <summary><c>o</c> followed by a digit, the OpenAI o-series (FR.33.15).</summary>
	[GeneratedRegex(@"^o\d", RegexOptions.IgnoreCase)]
	private static partial Regex OSeriesPattern();
}
