using System;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>Builds the real <see cref="OrchestrationPolicy"/> over a test's own settings and catalogs, for the <c>AgentMcpServer</c> tests (FR.16.17).</summary>
/// <remarks>Created by Claude</remarks>
internal static class McpPolicyHelper
{
	/// <summary>The policy with the real reach table (read from <paramref name="settings"/> on every call) and a fresh turn registry.</summary>
	public static OrchestrationPolicy Create(AppSettingsService settings, IClaudeModelService models, ISessionModelCatalog catalog, IModelTierResolver tiers,
		IApiModelRegistry? apiModels = null, TimeProvider? clock = null, ITurnModelRegistry? turnModels = null, Serilog.ILogger? log = null) =>
		new(catalog, tiers, new OrchestrationReachTable(settings), turnModels ?? new JournalTurnModels(), new SessionModelSettings(settings, models, catalog), models, apiModels, clock, log);

	/// <summary>A policy over just a model service: the catalog without GPT or API models and the default tier resolver.</summary>
	public static OrchestrationPolicy Create(AppSettingsService settings, IClaudeModelService models, ITurnModelRegistry? turnModels = null)
	{
		var catalog = new SessionModelCatalog(models);
		return Create(settings, models, catalog, new ModelTierResolver(settings, catalog), turnModels: turnModels);
	}
}
