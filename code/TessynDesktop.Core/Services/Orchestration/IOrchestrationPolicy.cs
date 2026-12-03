using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>The checks a session's worker models pass before a tool starts anything (FR.16.9 to FR.16.14), and the texts that go with them.</summary>
/// <remarks>Created by Claude</remarks>
public interface IOrchestrationPolicy
{
	/// <summary>The model of the caller's running turn if there is one, else the FR.12.35 resolution. <c>default</c> or no model gives null.</summary>
	string? ResolveCallerModel(SessionNodeModel caller);

	/// <summary>The domain of <see cref="ResolveCallerModel"/> (FR.16.10).</summary>
	ModelDomain CallerDomain(SessionNodeModel caller);

	/// <summary>Check 1 (FR.16.11): a missing, blank or <c>default</c> model is refused with the roster excerpt.</summary>
	Task<ReachCheck> CheckModelGivenAsync(SessionNodeModel caller, string? model, CancellationToken ct);

	/// <summary>
	/// Checks 2 to 4 (FR.16.13), in order: local availability (with the on-demand re-read), the unknown model for a caller that is not on Claude,
	/// the domain, the tier (the FR.16.2 text, unchanged). Logs every refusal at Information level. The API and GPT "known model" checks stay in
	/// <c>AgentMcpServer</c> and run between <see cref="CheckModelGivenAsync"/> and this method.
	/// </summary>
	Task<ReachCheck> CheckWorkerModelAsync(SessionNodeModel caller, string model, CancellationToken ct);

	/// <summary>The roster excerpt of FR.16.11: the caller's own-domain models up to its tier, then the available local ones; at most 12.</summary>
	Task<string> RosterExcerptAsync(SessionNodeModel caller, CancellationToken ct);

	/// <summary>The markdown of <c>list_models</c> (FR.16.14); <paramref name="all"/> adds the models of the other domains the reach table allows.</summary>
	Task<string> BuildModelListAsync(SessionNodeModel caller, bool all, CancellationToken ct);
}
