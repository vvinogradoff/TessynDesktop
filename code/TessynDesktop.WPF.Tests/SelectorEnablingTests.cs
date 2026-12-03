using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.Rendering;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Tests;

/// <summary>
/// FR.11.16 (TC.ME.10): the model, effort and profile selectors and the Tools control. (a) Profile off for an API or local model; (b) Effort off for a
/// model without efforts; (c) all four off while a streaming process is alive, on again when it ends. Disabling never changes a selection.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class SelectorEnablingTests
{
	private const string Node = "a";

	private static readonly ModelEffortDto[] Efforts = [new("max"), new("high"), new("medium"), new("low")];

	private readonly FakeTessynClient _client = new();

	public SelectorEnablingTests()
	{
		_client.Catalog = new CatalogResult(
			[
				new ModelOptionDto("default", "Default", null, Efforts: Efforts),
				new ModelOptionDto("opus", "Opus", ModelProvider.Anthropic, Efforts: Efforts),
				new ModelOptionDto("plain", "No reasoning", ModelProvider.Anthropic, Efforts: []),
				new ModelOptionDto("api:x", "API with reasoning", ModelProvider.Api, Efforts: Efforts),
				new ModelOptionDto("api:y", "API without reasoning", ModelProvider.Api, Efforts: []),
				new ModelOptionDto("llama", "Llama", ModelProvider.Ollama, Efforts: []),
			],
			["default", "max", "high", "medium", "low"],
			[new ProfileOptionDto("default", "Default"), new ProfileOptionDto("p1", "Work")]);
		_client.LocalToolsGetHandler = _ => new LocalToolsDto(true, ["Read"], false, [], ["Read", "Bash"], []);
	}

	private async Task<SessionPaneViewModel> OpenedAsync(bool alive = false)
	{
		var session = FakeSession.WithEntries(2);
		session.StreamingMode = alive;
		session.StreamingAlive = alive;
		_client.Sessions[Node] = session;
		var pane = new SessionPaneViewModel(_client, new FakeTranscriptSurface(), new MarkdigEntryRenderer(new UrlPolicy()), new FakeUrlLauncher(), new ImmediateUiDispatcher(),
			new SwitchLatencyTracker(NullLogger<SwitchLatencyTracker>.Instance), NullLogger<SessionPaneViewModel>.Instance)
		{
			LiveFlushInterval = TimeSpan.Zero,
		};
		await pane.LoadCatalogAsync();
		await pane.OpenAsync(Node);
		await pane.SessionOptions.Idle;
		await pane.LocalTools.Idle;
		return pane;
	}

	private void PushAlive(bool alive) =>
		_client.RaiseNotification("session.changed", new SessionChangedPayload(new SessionStateDto(Node, false, alive, null, false, null, null, false, null)));

	/// <summary>The table of TC.ME.10: model × alive → model, effort, profile enabled; Tools locked (Tools shows only for API and local models).</summary>
	[Theory]
	[InlineData("opus", false, true, true, true)]
	[InlineData("opus", true, false, false, false)]
	[InlineData("plain", false, true, false, true)]
	[InlineData("api:x", false, true, true, false)]
	[InlineData("api:y", false, true, false, false)]
	[InlineData("api:x", true, false, false, false)]
	[InlineData("llama", false, true, false, false)]
	[InlineData("default", false, true, true, true)]
	public async Task Matrix(string model, bool alive, bool modelOn, bool effortOn, bool profileOn)
	{
		using var pane = await OpenedAsync();
		pane.SelectedModel = pane.Models.Single(m => m.Id == model);
		PushAlive(alive);

		Assert.Equal(modelOn, pane.IsModelSelectorEnabled);
		Assert.Equal(effortOn, pane.IsEffortSelectorEnabled);
		Assert.Equal(profileOn, pane.IsProfileSelectorEnabled);
		Assert.Equal(alive, pane.LocalTools.IsLocked);
		Assert.Equal(model is "api:x" or "api:y" or "llama", pane.LocalTools.IsVisible);
		if (pane.LocalTools.IsVisible)
			Assert.Equal(!alive, pane.LocalTools.ToggleEnabledCommand.CanExecute(null));
	}

	[Fact]
	public async Task OpeningASessionWithALiveProcess_LocksAtOnce()
	{
		using var pane = await OpenedAsync(alive: true);

		Assert.False(pane.IsModelSelectorEnabled);
		Assert.False(pane.IsEffortSelectorEnabled);
		Assert.False(pane.IsProfileSelectorEnabled);
		Assert.True(pane.LocalTools.IsLocked);
	}

	[Fact]
	public async Task AliveFlipsFalse_ReEnables_AndKeepsTheSelections()
	{
		using var pane = await OpenedAsync();
		pane.SelectedModel = pane.Models.Single(m => m.Id == "opus");
		pane.SelectedEffort = pane.Efforts.Single(e => e.Id == "high");
		pane.SelectedProfile = pane.Profiles.Single(p => p.Id == "p1");
		var changes = new List<string?>();
		pane.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

		PushAlive(true);   // a process started (a streaming send)
		Assert.False(pane.IsModelSelectorEnabled);
		Assert.Contains(nameof(SessionPaneViewModel.IsModelSelectorEnabled), changes);

		PushAlive(false);   // it ended: Stop, Reload session, Streaming off or the process exited
		Assert.True(pane.IsModelSelectorEnabled);
		Assert.True(pane.IsEffortSelectorEnabled);
		Assert.True(pane.IsProfileSelectorEnabled);
		Assert.Equal("opus", pane.SelectedModel!.Id);
		Assert.Equal("high", pane.SelectedEffort!.Id);
		Assert.Equal("p1", pane.SelectedProfile!.Id);
	}

	[Fact]
	public async Task Disabled_DoesNotClearTheSelection()
	{
		using var pane = await OpenedAsync();
		pane.SelectedProfile = pane.Profiles.Single(p => p.Id == "p1");

		pane.SelectedModel = pane.Models.Single(m => m.Id == "api:y");   // (a) and (b): both disabled

		Assert.False(pane.IsProfileSelectorEnabled);
		Assert.False(pane.IsEffortSelectorEnabled);
		Assert.Equal("p1", pane.SelectedProfile!.Id);   // still shown
		Assert.Equal("default", pane.SelectedEffort!.Id);   // the only entry of a model without efforts, kept visible
		Assert.Equal(["default"], pane.Efforts.Select(e => e.Id));

		pane.SelectedModel = pane.Models.Single(m => m.Id == "opus");
		Assert.True(pane.IsProfileSelectorEnabled);
		Assert.True(pane.IsEffortSelectorEnabled);
		Assert.Equal("p1", pane.SelectedProfile!.Id);
	}
}
