using System.Collections.Generic;
using System.Linq;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <inheritdoc cref="IOrchestrationReachTable" />
/// <remarks>Stateless: reads the stored table on every call. Created by Claude.</remarks>
public sealed class OrchestrationReachTable : IOrchestrationReachTable
{
	private readonly IAppSettingsService _appSettings;

	public OrchestrationReachTable(IAppSettingsService appSettings)
	{
		_appSettings = appSettings;
	}

	/// <inheritdoc />
	public IReadOnlyList<OrchestrationReachRowModel> Normalise(IEnumerable<OrchestrationReachRowModel>? rows)
	{
		var written = (rows ?? []).Where(r => r != null).GroupBy(r => r.Caller).ToDictionary(g => g.Key, g => g.First());
		var result  = new List<OrchestrationReachRowModel>(Constants.Orchestration.DefaultReach.Count);

		foreach (var (caller, defaults) in Constants.Orchestration.DefaultReach)
		{
			var source = written.TryGetValue(caller, out var row) ? row.Targets ?? [] : defaults.ToList();
			var always = Constants.Orchestration.AlwaysCell(caller);

			// Enum order keeps the stored table stable; the always cell is on, the n/a cells are off.
			var targets = System.Enum.GetValues<ReachTarget>()
				.Where(t => t == always || (source.Contains(t) && !Constants.Orchestration.IsNotApplicable(caller, t)))
				.ToList();

			result.Add(new OrchestrationReachRowModel { Caller = caller, Targets = targets });
		}

		return result;
	}

	/// <inheritdoc />
	public IReadOnlyList<OrchestrationReachRowModel> Current()
	{
		lock (_appSettings.SyncRoot)
			return Normalise(_appSettings.Settings.OrchestrationReach);
	}

	/// <inheritdoc />
	public bool AreDefaults(IEnumerable<OrchestrationReachRowModel>? rows)
	{
		var a = Normalise(rows);
		var b = Normalise(null);
		return a.Zip(b).All(p => p.First.Caller == p.Second.Caller && p.First.Targets.SequenceEqual(p.Second.Targets));
	}

	/// <inheritdoc />
	public bool Allows(ModelDomain caller, ModelDomain target)
	{
		var cell = Classify(caller, target);
		var row  = Current().First(r => r.Caller == caller.Kind);
		return row.Targets.Contains(cell);
	}

	private ReachTarget Classify(ModelDomain caller, ModelDomain target) => target.Kind switch
	{
		ModelDomainKind.Claude => ReachTarget.Claude,
		ModelDomainKind.Gpt    => ReachTarget.Gpt,
		ModelDomainKind.Local  => ReachTarget.Local,
		_                      => caller.Kind == ModelDomainKind.Api && caller.Host is not null && caller.Equals(target) ? ReachTarget.ApiSameEndpoint : ReachTarget.ApiOtherEndpoints,
	};
}
