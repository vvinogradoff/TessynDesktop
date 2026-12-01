using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;

namespace Tessyn.Web.E2E.Tests.Harness;

/// <summary>A fixed two-model catalogue, plus the API models of the registry when the harness has one (FR.34.9).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class FakeModelService : IClaudeModelService
{
	public const string SonnetId = "claude-sonnet-e2e";
	public const string OpusId = "claude-opus-e2e";

	private static readonly ClaudeModelInfo[] Models =
	[
		new(SonnetId, "sonnet", "Sonnet E2E"),
		new(OpusId, "opus", "Opus E2E"),
	];

	private readonly IApiModelRegistry? _apiModels;

	public FakeModelService(IApiModelRegistry? apiModels = null) => _apiModels = apiModels;

	public event EventHandler? ModelsUpdated { add { } remove { } }

	public IReadOnlyList<ClaudeModelInfo> GetCachedModels() =>
		_apiModels is null
			? Models
			: [.. Models, .. _apiModels.GetAll().Select(m => new ClaudeModelInfo(m.Id, string.Empty, m.DisplayName, ModelProvider.Api, true, m.SupportsReasoning, m.SupportsVision))];

	public Task EnsureModelsLoadedAsync() => Task.CompletedTask;
}
