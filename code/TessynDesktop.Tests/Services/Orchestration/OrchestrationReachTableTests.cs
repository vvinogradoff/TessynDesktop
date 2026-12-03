using System;
using System.IO;
using System.Linq;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>TC.DOM.05, TC.DOM.06, TC.DOM.08, TC.DOM.40 (FR.16.8).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class OrchestrationReachTableTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "tessyn-reach-" + Guid.NewGuid().ToString("N"));
	private readonly AppSettingsService _settings;
	private readonly OrchestrationReachTable _table;

	private static readonly ModelDomain Deepseek = ModelDomain.Api("openrouter.ai", "openrouter");

	public OrchestrationReachTableTests()
	{
		_settings = new AppSettingsService(_dir);
		_table    = new OrchestrationReachTable(_settings);
	}

	public void Dispose()
	{
		try { Directory.Delete(_dir, true); } catch (IOException) { }
	}

	private static ModelDomain Of(ModelDomainKind kind) => kind switch
	{
		ModelDomainKind.Claude => ModelDomain.Claude,
		ModelDomainKind.Gpt    => ModelDomain.Gpt,
		ModelDomainKind.Local  => ModelDomain.Local,
		_                      => Deepseek,
	};

	[Theory]
	// caller, target, expected (api target is "other endpoints" except in the API/API row, tested in TC_DOM_06)
	[InlineData(ModelDomainKind.Claude, ModelDomainKind.Claude, true)]
	[InlineData(ModelDomainKind.Claude, ModelDomainKind.Gpt,    false)]
	[InlineData(ModelDomainKind.Claude, ModelDomainKind.Api,    true)]
	[InlineData(ModelDomainKind.Claude, ModelDomainKind.Local,  true)]
	[InlineData(ModelDomainKind.Gpt,    ModelDomainKind.Claude, false)]
	[InlineData(ModelDomainKind.Gpt,    ModelDomainKind.Gpt,    true)]
	[InlineData(ModelDomainKind.Gpt,    ModelDomainKind.Api,    false)]
	[InlineData(ModelDomainKind.Gpt,    ModelDomainKind.Local,  true)]
	[InlineData(ModelDomainKind.Api,    ModelDomainKind.Claude, false)]
	[InlineData(ModelDomainKind.Api,    ModelDomainKind.Gpt,    false)]
	[InlineData(ModelDomainKind.Api,    ModelDomainKind.Api,    true)]
	[InlineData(ModelDomainKind.Api,    ModelDomainKind.Local,  true)]
	[InlineData(ModelDomainKind.Local,  ModelDomainKind.Claude, false)]
	[InlineData(ModelDomainKind.Local,  ModelDomainKind.Gpt,    false)]
	[InlineData(ModelDomainKind.Local,  ModelDomainKind.Api,    false)]
	[InlineData(ModelDomainKind.Local,  ModelDomainKind.Local,  true)]
	public void TC_DOM_05_Defaults_AllSixteenCells(ModelDomainKind caller, ModelDomainKind target, bool expected)
	{
		Assert.Null(_settings.Settings.OrchestrationReach);
		Assert.Equal(expected, _table.Allows(Of(caller), Of(target)));
	}

	[Fact]
	public void TC_DOM_05_Defaults_NullIsDefaults_AndRowsAreComplete()
	{
		var rows = _table.Current();
		Assert.Equal(4, rows.Count);
		Assert.True(_table.AreDefaults(null));
		Assert.True(_table.AreDefaults(rows));
		Assert.Equal(new[] { ReachTarget.Claude, ReachTarget.ApiOtherEndpoints, ReachTarget.Local }, rows.Single(r => r.Caller == ModelDomainKind.Claude).Targets);
	}

	[Fact]
	public void TC_DOM_06_Classification_ApiTargetForNonApiCallersIsOtherEndpoints()
	{
		// Every cell is on for a Claude caller, so the check passes only through the "other endpoints" cell.
		_settings.Settings.OrchestrationReach =
		[
			new OrchestrationReachRowModel { Caller = ModelDomainKind.Claude, Targets = [ReachTarget.ApiSameEndpoint] },
		];
		Assert.False(_table.Allows(ModelDomain.Claude, Deepseek)); // same-endpoint is n/a: dropped, the other cell is off

		_settings.Settings.OrchestrationReach =
		[
			new OrchestrationReachRowModel { Caller = ModelDomainKind.Claude, Targets = [ReachTarget.ApiOtherEndpoints] },
		];
		Assert.True(_table.Allows(ModelDomain.Claude, Deepseek));
	}

	[Fact]
	public void TC_DOM_06_Classification_ApiCallerSameEndpointNeedsHostAndKey()
	{
		var caller = Deepseek;
		var sameKeyHostCase = ModelDomain.Api("OpenRouter.AI", "OPENROUTER");
		var otherKey  = ModelDomain.Api("openrouter.ai", "other-key");
		var otherHost = ModelDomain.Api("api.venice.ai", "openrouter");

		// Defaults: API sessions reach their own endpoint ("always"), not other endpoints.
		Assert.True(_table.Allows(caller, Deepseek));
		Assert.True(_table.Allows(caller, sameKeyHostCase));
		Assert.False(_table.Allows(caller, otherKey));
		Assert.False(_table.Allows(caller, otherHost));

		_settings.Settings.OrchestrationReach =
		[
			new OrchestrationReachRowModel { Caller = ModelDomainKind.Api, Targets = [ReachTarget.ApiOtherEndpoints] },
		];
		Assert.True(_table.Allows(caller, otherKey));
		Assert.True(_table.Allows(caller, otherHost));
		Assert.True(_table.Allows(caller, Deepseek)); // same endpoint stays on
	}

	[Fact]
	public void TC_DOM_08_Normalise_AlwaysBackOn_NaDropped_MissingRowFilled_DuplicatesIgnored()
	{
		var written = new[]
		{
			// Claude: always cell off, n/a cell ticked, GPT ticked.
			new OrchestrationReachRowModel { Caller = ModelDomainKind.Claude, Targets = [ReachTarget.Gpt, ReachTarget.ApiSameEndpoint] },
			// A duplicate Claude row is ignored (the first wins).
			new OrchestrationReachRowModel { Caller = ModelDomainKind.Claude, Targets = [ReachTarget.Local] },
			// GPT, API and Local rows are missing except Local, which has everything on.
			new OrchestrationReachRowModel { Caller = ModelDomainKind.Local, Targets = [.. Enum.GetValues<ReachTarget>()] },
		};

		var rows = _table.Normalise(written);

		Assert.Equal(4, rows.Count);
		Assert.Equal(4, rows.Select(r => r.Caller).Distinct().Count());

		Assert.Equal(new[] { ReachTarget.Claude, ReachTarget.Gpt }, rows.Single(r => r.Caller == ModelDomainKind.Claude).Targets);
		Assert.Equal(new[] { ReachTarget.Gpt, ReachTarget.Local }, rows.Single(r => r.Caller == ModelDomainKind.Gpt).Targets);
		Assert.Equal(new[] { ReachTarget.ApiSameEndpoint, ReachTarget.Local }, rows.Single(r => r.Caller == ModelDomainKind.Api).Targets);
		Assert.Equal(new[] { ReachTarget.Claude, ReachTarget.Gpt, ReachTarget.ApiOtherEndpoints, ReachTarget.Local },
			rows.Single(r => r.Caller == ModelDomainKind.Local).Targets);
		Assert.False(_table.AreDefaults(written));
	}

	[Fact]
	public void TC_DOM_08_Normalise_AllCellsOffKeepsOnlyAlways()
	{
		var rows = _table.Normalise(Enum.GetValues<ModelDomainKind>().Select(k => new OrchestrationReachRowModel { Caller = k, Targets = [] }));
		Assert.Equal(new[] { ReachTarget.Claude }, rows.Single(r => r.Caller == ModelDomainKind.Claude).Targets);
		Assert.Equal(new[] { ReachTarget.Gpt }, rows.Single(r => r.Caller == ModelDomainKind.Gpt).Targets);
		Assert.Equal(new[] { ReachTarget.ApiSameEndpoint }, rows.Single(r => r.Caller == ModelDomainKind.Api).Targets);
		Assert.Equal(new[] { ReachTarget.Local }, rows.Single(r => r.Caller == ModelDomainKind.Local).Targets);
	}

	[Fact]
	public void TC_DOM_40_Persistence_RoundTrips_AsNames_AndAnEditAppliesAtOnce()
	{
		_settings.Settings.OrchestrationReach =
		[
			new OrchestrationReachRowModel { Caller = ModelDomainKind.Gpt, Targets = [ReachTarget.Gpt, ReachTarget.Claude] },
		];
		_settings.Save();

		var json = File.ReadAllText(Path.Combine(_dir, TessynDesktop.Constants.SettingsFileName));
		Assert.Contains("\"OrchestrationReach\"", json);
		Assert.Contains("\"Caller\": \"Gpt\"", json);
		Assert.Contains("\"Claude\"", json);

		var reloaded = new AppSettingsService(_dir);
		reloaded.Load();
		var row = Assert.Single(reloaded.Settings.OrchestrationReach!);
		Assert.Equal(ModelDomainKind.Gpt, row.Caller);
		Assert.Equal(new[] { ReachTarget.Gpt, ReachTarget.Claude }, row.Targets);

		// No cached table: an edit applies from the next call.
		var table = new OrchestrationReachTable(reloaded);
		Assert.True(table.Allows(ModelDomain.Gpt, ModelDomain.Claude));
		reloaded.Settings.OrchestrationReach = null;
		Assert.False(table.Allows(ModelDomain.Gpt, ModelDomain.Claude));
	}

	[Fact]
	public void TC_DOM_40_Persistence_FileWithoutTheMemberLoadsAsNull()
	{
		_settings.Save();
		var path = Path.Combine(_dir, TessynDesktop.Constants.SettingsFileName);
		Assert.DoesNotContain("OrchestrationReach", File.ReadAllText(path));

		var reloaded = new AppSettingsService(_dir);
		reloaded.Load();
		Assert.Null(reloaded.Settings.OrchestrationReach);
	}
}
