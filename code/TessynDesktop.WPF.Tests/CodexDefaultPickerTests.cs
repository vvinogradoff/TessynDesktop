using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.Models.Remote;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.Rendering;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Tests;

/// <summary>
/// TC.CX.55 (FR.33.21, FR.12.37): the command bar of a daemon with no Claude CLI and Codex ready. Default is tagged <c>codex</c>, so its profile list is the
/// ChatGPT profiles; no Claude-engine model is listed; a session pinned to a Claude model shows Default and sends nothing for the model.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class CodexDefaultPickerTests
{
	private const string Node = "g";

	private readonly FakeTessynClient _client = new() { Catalog = CodexCatalogs.CodexDefault() };

	private async Task<SessionPaneViewModel> OpenedAsync(LastUsedSettingsDto? lastUsed = null)
	{
		var session = FakeSession.WithEntries(2, "G");
		if (lastUsed != null)
			session.LastUsed = lastUsed;
		_client.Sessions[Node] = session;
		var pane = new SessionPaneViewModel(_client, new FakeTranscriptSurface(), new MarkdigEntryRenderer(new UrlPolicy()), new FakeUrlLauncher(), new ImmediateUiDispatcher(),
			new SwitchLatencyTracker(NullLogger<SwitchLatencyTracker>.Instance), NullLogger<SessionPaneViewModel>.Instance);
		await pane.OpenAsync(Node);
		await pane.LoadCatalogAsync();
		return pane;
	}

	[Fact]
	public async Task Default_is_selected_shows_the_ChatGPT_profiles_and_the_GPT_efforts_and_lists_no_Claude_model()
	{
		using var pane = await OpenedAsync();

		Assert.Equal("default", pane.SelectedModel!.Id);
		Assert.True(pane.SelectedModel.IsCodex);
		Assert.Equal(["default", "header:GPT (ChatGPT plan)", "gpt-x-sol", "gpt-x-astra", "gpt-x-luna"], pane.Models.Select(m => m.Id));
		Assert.DoesNotContain(pane.Models, m => m.Id is "claude-opus-4-8" or "qwen3");
		Assert.Equal([CodexCatalogs.ChatGptProfile], pane.Profiles.Select(p => p.Id));
		Assert.Equal(CodexCatalogs.ChatGptProfile, pane.SelectedProfile!.Id);
		Assert.Equal(["default", "low", "medium", "high", "xhigh"], pane.Efforts.Select(e => e.Id));
	}

	[Fact]
	public async Task A_session_pinned_to_a_Claude_model_shows_Default_and_a_send_does_not_pin_anything()
	{
		using var pane = await OpenedAsync(new LastUsedSettingsDto("claude-opus-4-8", "default", "default", "[Sys] Default"));

		Assert.Equal("default", pane.SelectedModel!.Id);   // the pin is not listed, so the picker falls back to Default

		pane.InputText = "hi";
		await pane.SendCommand.ExecuteAsync(null);

		Assert.Null(_client.TurnSends.Single().ModelId);   // nothing picked, so the daemon keeps the stored pin
	}
}
