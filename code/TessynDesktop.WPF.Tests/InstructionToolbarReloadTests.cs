using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.Models.Remote;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.Rendering;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Tests;

/// <summary>The Reload session button of the instruction toolbar (FR.11.15, TC.ME.09): gating, no dialog, busy while in flight, failure notice.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class InstructionToolbarReloadTests
{
	private const string Node = "a";

	private sealed class CountingDialogs : IDialogService
	{
		public int Asked { get; private set; }

		public void CancelPending()
		{
		}

		public Task<bool> ConfirmAsync(ConfirmDialogRequest request)
		{
			Asked++;
			return Task.FromResult(true);
		}

		public Task<string?> InputAsync(InputDialogRequest request) => Task.FromResult<string?>(null);

		public Task<string?> ChoiceAsync(ChoiceDialogRequest request) => Task.FromResult<string?>(null);
	}

	private readonly FakeTessynClient _client = new();
	private readonly CountingDialogs _dialogs = new();

	private async Task<SessionPaneViewModel> OpenedAsync(Action<FakeSession>? configure = null)
	{
		var session = FakeSession.WithEntries(2);
		configure?.Invoke(session);
		_client.Sessions[Node] = session;
		var pane = new SessionPaneViewModel(_client, new FakeTranscriptSurface(), new MarkdigEntryRenderer(new UrlPolicy()), new FakeUrlLauncher(), new ImmediateUiDispatcher(),
			new SwitchLatencyTracker(NullLogger<SwitchLatencyTracker>.Instance), NullLogger<SessionPaneViewModel>.Instance)
		{
			LiveFlushInterval = TimeSpan.Zero,
			Dialogs = _dialogs,
		};
		await pane.OpenAsync(Node);
		await pane.SessionOptions.Idle;
		return pane;
	}

	private void PushState(bool alive, bool? resumable) =>
		_client.RaiseNotification("session.changed", new SessionChangedPayload(new SessionStateDto(Node, false, alive, null, false, null, null, false, null, Resumable: resumable)));

	[Fact]
	public async Task Reload_CallsSessionReload_WithoutADialog()
	{
		_client.ReloadHandler = _ => Task.FromResult(new SessionReloadResult(true));
		using var pane = await OpenedAsync(s => s.StreamingAlive = true);

		Assert.True(pane.Instruction.ReloadCommand.CanExecute(null));
		await pane.Instruction.ReloadCommand.ExecuteAsync(null);

		Assert.Contains("session.reload:a", _client.Calls);
		Assert.Equal(0, _dialogs.Asked);
		Assert.Equal(string.Empty, pane.Instruction.Notice);
	}

	[Theory]
	[InlineData(true, false, true)]    // a live process
	[InlineData(false, true, true)]    // a conversation to resume
	[InlineData(false, null, true)]    // unknown (no sweep yet, or just cleared by a reload): counts as having a conversation
	[InlineData(false, false, false)]  // neither
	public async Task Reload_EnabledWhenAliveOrResumableOrUnknown_DisabledWhenNeither(bool alive, bool? resumable, bool enabled)
	{
		using var pane = await OpenedAsync(s => { s.StreamingAlive = alive; s.Resumable = resumable; });

		Assert.Equal(enabled, pane.Instruction.ReloadCommand.CanExecute(null));

		// The same rule follows the state pushes.
		PushState(alive: false, resumable: false);
		Assert.False(pane.Instruction.ReloadCommand.CanExecute(null));
		PushState(alive: true, resumable: false);
		Assert.True(pane.Instruction.ReloadCommand.CanExecute(null));
	}

	[Fact]
	public void Reload_DisabledWithNoSessionOpen()
	{
		var toolbar = new InstructionToolbarViewModel(_client, new SessionOptionsViewModel(_client, new ImmediateUiDispatcher(), NullLogger.Instance), NullLogger.Instance);
		toolbar.Open(null);

		Assert.False(toolbar.ReloadCommand.CanExecute(null));
	}

	[Fact]
	public async Task Reload_DisabledWhileTheCallIsInFlight()
	{
		var answer = new TaskCompletionSource<SessionReloadResult>();
		_client.ReloadHandler = _ => answer.Task;
		using var pane = await OpenedAsync(s => s.StreamingAlive = true);

		var running = pane.Instruction.ReloadCommand.ExecuteAsync(null);

		Assert.True(pane.Instruction.IsBusy);
		Assert.False(pane.Instruction.ReloadCommand.CanExecute(null));
		Assert.False(pane.Instruction.CompactCommand.CanExecute(null));

		answer.SetResult(new SessionReloadResult(true));
		await running;

		Assert.False(pane.Instruction.IsBusy);
		Assert.True(pane.Instruction.ReloadCommand.CanExecute(null));
	}

	[Fact]
	public async Task Reload_Failure_ShowsTheNotice()
	{
		_client.ReloadHandler = _ => throw new InvalidOperationException("daemon gone");
		using var pane = await OpenedAsync(s => s.StreamingAlive = true);

		await pane.Instruction.ReloadCommand.ExecuteAsync(null);

		Assert.Equal(Constants.ToolbarTexts.ReloadFailed + "daemon gone", pane.Instruction.Notice);
		Assert.False(pane.Instruction.IsBusy);
	}
}
