using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Services;

/// <inheritdoc cref="IOrchestrationPolicy" />
/// <remarks>
/// Stateless (transient): every call reads the running turn, the settings, the reach table and the catalogs afresh. Created by Claude.
/// </remarks>
public sealed class OrchestrationPolicy : IOrchestrationPolicy
{
	private readonly ILogger _log;
	private readonly ISessionModelCatalog _catalog;
	private readonly IModelTierResolver _tiers;
	private readonly IOrchestrationReachTable _reach;
	private readonly ITurnModelRegistry _turnModels;
	private readonly ISessionModelSettings _modelSettings;
	private readonly IClaudeModelService _models;
	private readonly IApiModelRegistry? _apiModels;
	private readonly TimeProvider _clock;
	private readonly IClaudeCliAvailability? _claudeCli;

	/// <param name="claudeCli">FR.16.12, FR.33.21: local models run through Claude Code; null means it is available.</param>
	public OrchestrationPolicy(ISessionModelCatalog catalog, IModelTierResolver tiers, IOrchestrationReachTable reach, ITurnModelRegistry turnModels,
		ISessionModelSettings modelSettings, IClaudeModelService models, IApiModelRegistry? apiModels = null, TimeProvider? clock = null,
		ILogger? log = null, IClaudeCliAvailability? claudeCli = null)
	{
		_claudeCli     = claudeCli;
		_log           = log ?? Log.ForContext<OrchestrationPolicy>();
		_catalog       = catalog;
		_tiers         = tiers;
		_reach         = reach;
		_turnModels    = turnModels;
		_modelSettings = modelSettings;
		_models        = models;
		_apiModels     = apiModels;
		_clock         = clock ?? TimeProvider.System;
	}

	/// <inheritdoc />
	public string? ResolveCallerModel(SessionNodeModel caller)
	{
		// FR.16.10: with no running turn the caller is resolved as its turn would be, so FR.33.21's default GPT model applies.
		var model = _turnModels.TryGetRunning(caller.NodeId, out var running) ? running : _modelSettings.ResolveTurn(caller, null).ModelId;
		return IsDefaultOrBlank(model) ? null : model;
	}

	/// <summary>FR.16.12: false when Claude Code, which runs every local model, is not installed.</summary>
	private bool LocalModelsRunnable => _claudeCli?.IsAvailable() ?? true;

	/// <inheritdoc />
	public ModelDomain CallerDomain(SessionNodeModel caller) => _catalog.DomainOf(ResolveCallerModel(caller));

	/// <inheritdoc />
	public async Task<ReachCheck> CheckModelGivenAsync(SessionNodeModel caller, string? model, CancellationToken ct)
	{
		if (!IsDefaultOrBlank(model))
			return ReachCheck.Ok;

		var excerpt = await RosterExcerptAsync(caller, ct);
		return Refuse(caller, model, null, ReachRefusal.ModelMissing, string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.ModelRequiredFormat, excerpt));
	}

	/// <inheritdoc />
	public async Task<ReachCheck> CheckWorkerModelAsync(SessionNodeModel caller, string model, CancellationToken ct)
	{
		var callerModel  = ResolveCallerModel(caller);
		var callerDomain = _catalog.DomainOf(callerModel);
		var target       = _catalog.DomainOf(model);

		// 1. Local availability (FR.16.12): a local model, or an id with an Ollama tag, re-reads the list when it is older than 30 s.
		if (target.Kind == ModelDomainKind.Local)
		{
			if (!LocalModelsRunnable)
				return Refuse(caller, model, target, ReachRefusal.LocalUnavailable, string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.LocalNeedsClaudeFormat, model));

			var availability = await _models.RefreshOllamaAsync(TimeSpan.FromSeconds(Constants.Ollama.AvailabilityMaxAgeSeconds), ct);
			target = _catalog.DomainOf(model);
			if (!target.IsAvailable)
			{
				var ids = availability.Models.Count == 0
					? Constants.Orchestration.NoLocalModels
					: string.Join(Constants.Orchestration.RosterSeparator, availability.Models.Select(m => m.Id));
				return Refuse(caller, model, target, ReachRefusal.LocalUnavailable,
					string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.LocalUnavailableFormat, model, availability.BaseUrl, ids));
			}
		}

		// 2. Unknown model, for a caller that is not on Claude (FR.16.13): in no catalog, not api:, not GPT-looking, no tag.
		if (callerDomain.Kind != ModelDomainKind.Claude && target.Kind == ModelDomainKind.Claude && _catalog.Find(model) is null)
		{
			var excerpt = await RosterExcerptAsync(caller, ct);
			return Refuse(caller, model, target, ReachRefusal.Unknown, string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.UnknownModelFormat, model, excerpt));
		}

		// 3. Domain (FR.16.8).
		if (!_reach.Allows(callerDomain, target))
		{
			var excerpt = await RosterExcerptAsync(caller, ct);
			return Refuse(caller, model, target, ReachRefusal.Domain,
				string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.DomainRefusalFormat,
					callerModel ?? Constants.Remote.DefaultOptionId, callerDomain.Label, model, target.Label, excerpt));
		}

		// 4. Tier (FR.16.2, the text unchanged).
		var callerTier = _tiers.GetTier(callerModel);
		var targetTier = _tiers.GetTier(model);
		if (callerTier < targetTier)
		{
			return Refuse(caller, model, target, ReachRefusal.Tier,
				string.Format(CultureInfo.InvariantCulture, Constants.Agent.TierViolationSpawnFormat,
					_tiers.TierName(callerTier), _tiers.TierName(targetTier), callerModel ?? Constants.Remote.DefaultOptionId, model));
		}

		return ReachCheck.Ok;
	}

	/// <inheritdoc />
	public Task<string> RosterExcerptAsync(SessionNodeModel caller, CancellationToken ct)
	{
		var callerDomain = CallerDomain(caller);
		var callerTier   = _tiers.GetTier(ResolveCallerModel(caller));

		var rows = OwnDomainRows(callerDomain, callerTier).ToList();
		if (callerDomain.Kind != ModelDomainKind.Local && _reach.Allows(callerDomain, ModelDomain.Local) && LocalModelsRunnable)
			rows.AddRange(LocalRows(_models.GetCachedModels().Where(m => m.Provider == ModelProvider.Ollama)));

		if (rows.Count == 0)
			return Task.FromResult(Constants.Orchestration.NoLocalModels);

		var shown = rows.Take(Constants.Orchestration.RosterExcerptMax)
			.Select(r => string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.RosterEntryFormat, r.Id, r.Tier, Constants.Orchestration.RoleOf(r.Tier)))
			.ToList();
		if (rows.Count > Constants.Orchestration.RosterExcerptMax)
			shown.Add(string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.RosterMoreFormat, rows.Count - Constants.Orchestration.RosterExcerptMax));

		return Task.FromResult(string.Join(Constants.Orchestration.RosterSeparator, shown));
	}

	/// <inheritdoc />
	public async Task<string> BuildModelListAsync(SessionNodeModel caller, bool all, CancellationToken ct)
	{
		// FR.16.12: without Claude Code no local model can run, so Ollama is not read.
		var availability = LocalModelsRunnable
			? await _models.RefreshOllamaAsync(TimeSpan.FromSeconds(Constants.Ollama.AvailabilityMaxAgeSeconds), ct)
			: null;

		var callerModel  = ResolveCallerModel(caller);
		var callerDomain = _catalog.DomainOf(callerModel);
		var callerTier   = _tiers.GetTier(callerModel);
		var role         = Constants.Orchestration.RoleOf(callerTier);

		var lines = new List<string>
		{
			callerModel is null
				? string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.ListYouDefaultFormat, callerDomain.Label, callerTier, role)
				: string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.ListYouFormat,
					callerModel, _catalog.Find(callerModel)?.DisplayName ?? callerModel, callerDomain.Label, callerTier, role),
		};

		// The local models come from the list just read, and only when the caller's row allows Local (a local caller's own domain is local).
		var localRows = LocalRows(availability is { Reachable: true } ? availability.Models : []);
		var ownRows   = callerDomain.Kind == ModelDomainKind.Local ? localRows : OwnDomainRows(callerDomain, callerTier).ToList();
		var rows      = callerDomain.Kind != ModelDomainKind.Local && _reach.Allows(callerDomain, ModelDomain.Local) ? [.. ownRows, .. localRows] : ownRows;
		lines.AddRange(Table(rows));

		if (availability is null)
			lines.Add(Constants.Orchestration.ListLocalNeedsClaude);
		else
		{
			var ageSeconds = Math.Max(0, (long)(_clock.GetUtcNow() - availability.CheckedAt).TotalSeconds);
			lines.Add(availability.Reachable
				? string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.ListOllamaRunningFormat, availability.Models.Count, ageSeconds)
				: string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.ListOllamaDownFormat, availability.BaseUrl));
		}

		var otherLabels = OtherDomainLabels(callerDomain);
		lines.Add(otherLabels.Count == 0
			? Constants.Orchestration.ListNoOthers
			: string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.ListAlsoFormat, string.Join(Constants.Orchestration.ListLabelSeparator, otherLabels)));

		if (all)
		{
			var others = OtherDomainRows(callerDomain, callerTier).ToList();
			if (others.Count > 0)
			{
				lines.Add(string.Empty);
				lines.AddRange(Table(others));
			}
		}

		return string.Join('\n', lines);
	}

	// ── Models of each domain ─────────────────────────────────────────────────

	/// <summary>The caller's own-domain models up to its tier, highest tier first (an API caller's own domain is its endpoint).</summary>
	private IEnumerable<ListedModel> OwnDomainRows(ModelDomain callerDomain, int callerTier) => callerDomain.Kind switch
	{
		ModelDomainKind.Claude => ClaudeRows(callerTier),
		ModelDomainKind.Gpt    => GptRows(callerTier),
		ModelDomainKind.Api    => ApiRows(callerTier, d => callerDomain.Host is not null && d.Equals(callerDomain)),
		_                      => LocalRows(_models.GetCachedModels().Where(m => m.Provider == ModelProvider.Ollama)),
	};

	/// <summary>The other domains the caller's row allows, other than Local (listed in the first table), up to the caller's tier.</summary>
	private IEnumerable<ListedModel> OtherDomainRows(ModelDomain callerDomain, int callerTier)
	{
		var rows = new List<ListedModel>();
		if (callerDomain.Kind != ModelDomainKind.Claude && _reach.Allows(callerDomain, ModelDomain.Claude))
			rows.AddRange(ClaudeRows(callerTier));
		if (callerDomain.Kind != ModelDomainKind.Gpt && _reach.Allows(callerDomain, ModelDomain.Gpt))
			rows.AddRange(GptRows(callerTier));
		rows.AddRange(ApiRows(callerTier, d => !(callerDomain.Kind == ModelDomainKind.Api && callerDomain.Host is not null && d.Equals(callerDomain)) && _reach.Allows(callerDomain, d)));
		return Order(rows);
	}

	/// <summary>The labels of the other domains the caller's row allows, for the "You may also start" line.</summary>
	private List<string> OtherDomainLabels(ModelDomain callerDomain)
	{
		var labels = new List<string>();
		if (callerDomain.Kind != ModelDomainKind.Claude && _reach.Allows(callerDomain, ModelDomain.Claude))
			labels.Add(Constants.Orchestration.LabelClaude);
		if (callerDomain.Kind != ModelDomainKind.Gpt && _reach.Allows(callerDomain, ModelDomain.Gpt))
			labels.Add(Constants.Orchestration.LabelGpt);
		// The "API, other endpoints" cell: for a Claude, GPT or local caller every API model is on another endpoint.
		if (_reach.Current().First(r => r.Caller == callerDomain.Kind).Targets.Contains(ReachTarget.ApiOtherEndpoints))
			labels.Add(Constants.Orchestration.LabelApiAny);
		return labels;
	}

	private IEnumerable<ListedModel> ClaudeRows(int callerTier) =>
		Order(_catalog.GetModels().Where(m => m.Provider == ModelProvider.Anthropic)
			.Select(m => new ListedModel(m.Id, m.DisplayName, ModelDomain.Claude, _tiers.GetTier(m.Id), string.Empty))
			.Where(r => r.Tier <= callerTier));

	private IEnumerable<ListedModel> GptRows(int callerTier) =>
		Order(_catalog.GetModels().Where(m => m.Provider == ModelProvider.OpenAI)
			.Select(m => new ListedModel(m.Id, m.DisplayName, ModelDomain.Gpt, _tiers.GetTier(m.Id), GptNotes(m)))
			.Where(r => r.Tier <= callerTier));

	/// <summary>API models with a key whose domain passes <paramref name="include"/>, up to the caller's tier.</summary>
	private IEnumerable<ListedModel> ApiRows(int callerTier, Func<ModelDomain, bool> include)
	{
		if (_apiModels is null)
			return [];

		var rows = new List<ListedModel>();
		foreach (var def in _apiModels.GetAll())
		{
			var domain = _catalog.DomainOf(def.Id);
			var tier   = _tiers.GetTier(def.Id);
			if (tier > callerTier || !_apiModels.HasKey(def) || !include(domain))
				continue;
			rows.Add(new ListedModel(def.Id, string.IsNullOrEmpty(def.DisplayName) ? def.Id : def.DisplayName, domain, tier, ApiNotes(def, domain)));
		}
		return Order(rows);
	}

	/// <summary>Local models are tier 0 (FR.16.14); the note says whether they take tools.</summary>
	private static List<ListedModel> LocalRows(IEnumerable<ClaudeModelInfo> models) =>
		[.. models.Select(m => new ListedModel(m.Id, string.IsNullOrEmpty(m.DisplayName) ? m.Id : m.DisplayName, ModelDomain.Local, 0,
			Constants.Orchestration.NoteFree + Constants.Orchestration.NoteSeparator + (m.SupportsTools ? Constants.Orchestration.NoteTools : Constants.Orchestration.NoteNoTools)))];

	private static IEnumerable<ListedModel> Order(IEnumerable<ListedModel> rows) =>
		rows.OrderByDescending(r => r.Tier).ThenBy(r => r.Id, StringComparer.OrdinalIgnoreCase);

	// ── Notes and tables ──────────────────────────────────────────────────────

	private static string GptNotes(SessionModelEntryModel model)
	{
		var notes = new List<string>();
		if (model.InputModalities.Any(m => string.Equals(m, Constants.Codex.Values.ImageModality, StringComparison.OrdinalIgnoreCase)))
			notes.Add(Constants.Orchestration.NoteVision);
		if (model.Efforts.Count > 0)
			notes.Add(Constants.Orchestration.NoteReasoning);
		return string.Join(Constants.Orchestration.NoteSeparator, notes);
	}

	private static string ApiNotes(ApiModelDefinition def, ModelDomain domain)
	{
		var notes = new List<string>();
		if (def.ContextWindow is > 0)
			notes.Add(string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.NoteContextFormat, ContextText(def.ContextWindow.Value)));
		if (def.SupportsVision)
			notes.Add(Constants.Orchestration.NoteVision);
		if (def.SupportsReasoning)
			notes.Add(Constants.Orchestration.NoteReasoning);

		var bills = string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.NoteBillsFormat, domain.Host, domain.KeyName);
		return notes.Count == 0 ? bills : string.Join(Constants.Orchestration.NoteSeparator, notes) + Constants.Orchestration.NoteBillsJoin + bills;
	}

	/// <summary>256,000 gives <c>256k</c>, 1,000,000 gives <c>1M</c>.</summary>
	private static string ContextText(int tokens) =>
		tokens >= 1_000_000 && tokens % 1_000_000 == 0
			? string.Create(CultureInfo.InvariantCulture, $"{tokens / 1_000_000}M")
			: string.Create(CultureInfo.InvariantCulture, $"{(tokens + 500) / 1000}k");

	private static IEnumerable<string> Table(IReadOnlyList<ListedModel> rows)
	{
		yield return Constants.Orchestration.ListTableHeader;
		yield return Constants.Orchestration.ListTableSeparator;
		foreach (var r in rows)
			yield return string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.ListRowFormat,
				r.Id, r.Name, r.Domain.Label, r.Tier, Constants.Orchestration.RoleOf(r.Tier), r.Notes);
	}

	private static IEnumerable<string> Table(IEnumerable<ListedModel> rows) => Table(rows.ToList());

	// ── Refusals ──────────────────────────────────────────────────────────────

	private static bool IsDefaultOrBlank(string? model) =>
		string.IsNullOrWhiteSpace(model) || string.Equals(model, Constants.Remote.DefaultOptionId, StringComparison.OrdinalIgnoreCase);

	/// <summary>FR.16.13: logs the refusal at Information level (caller node, model and domain, requested model and domain, reason; no key, token or URL).</summary>
	private ReachCheck Refuse(SessionNodeModel caller, string? requested, ModelDomain? target, ReachRefusal reason, string message)
	{
		_log.Information("Orchestration refusal for node {CallerNode}: caller model {CallerModel} ({CallerDomain}), requested {Requested} ({TargetDomain}), reason {Reason}",
			caller.NodeId, ResolveCallerModel(caller) ?? Constants.Remote.DefaultOptionId, CallerDomain(caller).LogKey,
			string.IsNullOrWhiteSpace(requested) ? "(none)" : requested, target?.LogKey ?? "(none)", reason);
		return ReachCheck.Refuse(reason, message);
	}

	private sealed record ListedModel(string Id, string Name, ModelDomain Domain, int Tier, string Notes);
}
