using System;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;
using static TessynDesktop.Tests.Services.Orchestration.McpOrchestrationEnv;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>
/// Cross-part checks of the integration of FR.16.7 to FR.16.17 (no single branch could make them): a settings edit made through the real
/// <see cref="GeneralSettingsSection"/> reaches the policy behind the real <see cref="AgentMcpServer"/> (TC.DOM.07 inside the daemon), and the
/// orchestration services resolve from a container registered the way <c>DaemonHost</c> registers them.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class OrchestrationIntegrationTests : IAsyncLifetime
{
	private McpOrchestrationEnv _e = null!;

	public async Task InitializeAsync() => _e = await McpOrchestrationEnv.CreateAsync();

	public Task DisposeAsync()
	{
		_e.Dispose();
		return Task.CompletedTask;
	}

	private const string Refusal = "Not allowed: a session on 'claude-opus-5-5' (Claude (Anthropic)) may not start 'gpt-x-sol' (GPT (ChatGPT plan)).";

	[Fact]
	public async Task A_settings_section_edit_opens_and_closes_the_reach_for_the_next_spawn_without_a_restart()
	{
		using var sections = new SettingsSectionService(_e.F.Settings, [new GeneralSettingsSection(new OrchestrationReachTable(_e.F.Settings))]);

		// The defaults refuse Claude -> GPT.
		Assert.StartsWith(Refusal, await ErrorOf(() => _e.Spawn(_e.Cl, "G0", "gpt-x-sol")));

		// Tick Claude -> GPT through the section: the next call passes the domain step.
		var version = sections.Update("general", JsonNode.Parse("""{"orchestrationReach":[{"caller":"claude","targets":["claude","gpt","apiOtherEndpoints","local"]}]}""")!, 1);
		await _e.Spawn(_e.Cl, "G1", "gpt-x-sol");
		Assert.Equal("gpt-x-sol", _e.Find("G1")!.ModelId);

		// Turn it off again (a reset): refused with the domain text, from the next call.
		sections.Update("general", JsonNode.Parse("""{"resetOrchestrationReach":true}""")!, version);
		Assert.StartsWith(Refusal, await ErrorOf(() => _e.Spawn(_e.Cl, "G2", "gpt-x-sol")));
		Assert.Null(_e.Find("G2"));
		Assert.Null(_e.F.Settings.Settings.OrchestrationReach);
	}

	[Fact]
	public async Task A_settings_section_edit_that_unticks_a_default_cell_refuses_it_with_the_domain_text()
	{
		using var sections = new SettingsSectionService(_e.F.Settings, [new GeneralSettingsSection(new OrchestrationReachTable(_e.F.Settings))]);
		await _e.Spawn(_e.Cl, "Q1", OrchestrationFixture.Qwen);

		sections.Update("general", JsonNode.Parse("""{"orchestrationReach":[{"caller":"claude","targets":["claude"]}]}""")!, 1);

		var error = await ErrorOf(() => _e.Spawn(_e.Cl, "Q2", OrchestrationFixture.Qwen));
		Assert.StartsWith("Not allowed: a session on 'claude-opus-5-5'", error);
		Assert.Null(_e.Find("Q2"));
	}

	[Fact]
	public void The_orchestration_services_and_the_general_section_resolve_from_a_container_registered_like_DaemonHost()
	{
		// DaemonHost.ConfigureServices is private to the exe project, so the test mirrors its orchestration registrations (DaemonHost.cs, FR.16.8, FR.16.10,
		// FR.33.14) over the fixture's real catalogs. IAgentMcpServer is not resolved: it needs about thirty daemon services (turn service, scheduler, Telegram, ...) that
		// only the exe project wires, and its policy parameter is covered by McpOrchestrationEnv.
		var services = new ServiceCollection();
		services.AddSingleton<IAppSettingsService>(_e.F.Settings);
		services.AddSingleton<IClaudeModelService>(_e.F.Models);
		services.AddSingleton<ISessionModelCatalog>(_e.F.Catalog);
		services.AddSingleton(_e.F.Registry);
		services.AddSingleton<TessynDesktop.Services.ApiModels.IApiModelRegistry>(_e.F.Registry);
		services.AddSingleton<ISessionModelSettings>(new SessionModelSettings(_e.F.Settings, _e.F.Models, _e.F.Catalog));
		services.AddTransient<IModelTierResolver, ModelTierResolver>();
		services.AddTransient<IOrchestrationReachTable, OrchestrationReachTable>();
		services.AddSingleton<IDaemonRunInfo, DaemonRunInfo>();
		services.AddSingleton<ITurnJournal, TurnJournal>();
		services.AddSingleton<ITurnModelRegistry, TurnModelRegistry>();
		services.AddTransient<IOrchestrationPolicy, OrchestrationPolicy>();
		services.AddSingleton<ISettingsSection, GeneralSettingsSection>();

		using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

		var policy = provider.GetRequiredService<IOrchestrationPolicy>();
		Assert.NotNull(policy);
		Assert.NotNull(provider.GetRequiredService<IOrchestrationReachTable>());
		Assert.Same(provider.GetRequiredService<ITurnModelRegistry>(), provider.GetRequiredService<ITurnModelRegistry>());
		Assert.IsType<GeneralSettingsSection>(provider.GetRequiredService<ISettingsSection>());
	}
}
