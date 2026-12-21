using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.Rendering;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Tests;

/// <summary>TC.ST.01.10: Stop's offer, the queue strip, the Stop notice and the queued Focus state (FR.12.29, FR.12.38, FR.12.40).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class StopQueueViewModelTests
{
	private const string Node = "a";

	private readonly FakeTessynClient _client = new();
	private readonly FakeTranscriptSurface _surface = new();

	private async Task<SessionPaneViewModel> OpenedAsync()
	{
		_client.Sessions[Node] = FakeSession.WithEntries(4);
		var pane = new SessionPaneViewModel(_client, _surface, new MarkdigEntryRenderer(new UrlPolicy()), new FakeUrlLauncher(), new ImmediateUiDispatcher(),
			new SwitchLatencyTracker(NullLogger<SwitchLatencyTracker>.Instance), NullLogger<SessionPaneViewModel>.Instance) { LiveFlushInterval = TimeSpan.Zero };
		await pane.OpenAsync(Node);
		return pane;
	}

	private void Workers(int count) => _client.RaiseNotification(RemoteProtocol.Events.SessionChanged, new SessionChangedPayload(
		new SessionStateDto(Node, false, false, null, false, null, null, false, null, RunningWorkerCount: count > 0 ? count : null)));

	private static SessionQueueItemDto Queued(string id, string state = RemoteProtocol.SessionQueue.StateQueued) =>
		new(id, state, "you", "first line " + id, DateTimeOffset.UtcNow);

	private async Task QueueIsAsync(SessionPaneViewModel pane, string sendNow, params SessionQueueItemDto[] items)
	{
		_client.Queues[Node] = new SessionQueueResult(Node, false, sendNow, items);
		_client.RaiseNotification(RemoteProtocol.Events.SessionQueueChanged, new SessionQueueChangedPayload(Node));
		await pane.WhenIdleAsync();
	}

	private static void AssertStop(SessionPaneViewModel pane, bool offered)
	{
		Assert.Equal(offered, pane.ShowStopButton);
		Assert.Equal(offered, pane.StopCommand.CanExecute(null));
	}

	[Fact]
	public async Task StopVisible_WhenTurnRunningOrQueued_OrWorkerRunning()
	{
		using var pane = await OpenedAsync();
		AssertStop(pane, false);

		_client.RaiseTurnStarted(Node, "t1");
		_client.RaiseTurnStatus(Node, "t1", TurnState.Running);
		AssertStop(pane, true);
		_client.RaiseTurnCompleted(Node, "t1");
		AssertStop(pane, false);

		_client.RaiseTurnStarted(Node, "t2");
		_client.RaiseTurnStatus(Node, "t2", TurnState.Queued);
		AssertStop(pane, true);
		_client.RaiseTurnCompleted(Node, "t2", cancelled: true);
		AssertStop(pane, false);

		await QueueIsAsync(pane, RemoteProtocol.SessionQueue.SendNowInterrupt, Queued("q1"));
		AssertStop(pane, true);
		await QueueIsAsync(pane, RemoteProtocol.SessionQueue.SendNowInterrupt, Queued("h1", RemoteProtocol.SessionQueue.StateHeld));
		AssertStop(pane, false);   // held items run nothing

		Workers(2);
		AssertStop(pane, true);
		Workers(0);
		AssertStop(pane, false);
	}

	[Fact]
	public async Task QueueStrip_RowsFollowSessionQueueChanged_HiddenWhenEmpty()
	{
		using var pane = await OpenedAsync();
		Assert.False(pane.HasQueue);

		await QueueIsAsync(pane, RemoteProtocol.SessionQueue.SendNowInterrupt, Queued("q1"), Queued("q2"), Queued("h1", RemoteProtocol.SessionQueue.StateHeld));

		Assert.True(pane.HasQueue);
		Assert.True(pane.HasHeld);
		Assert.Equal(["q1", "q2"], pane.QueuedRows.Select(r => r.Id));
		Assert.Equal(["h1"], pane.HeldRows.Select(r => r.Id));
		Assert.Equal("first line q1", pane.QueuedRows[0].FirstLine);
		Assert.Equal("you", pane.QueuedRows[0].Source);

		await pane.RemoveQueuedCommand.ExecuteAsync(pane.QueuedRows[0]);
		await pane.DiscardHeldCommand.ExecuteAsync(pane.HeldRows[0]);
		Assert.Contains($"session.queue.remove:{Node}:q1", _client.Calls);
		Assert.Contains($"session.queue.discard:{Node}:h1", _client.Calls);

		await QueueIsAsync(pane, RemoteProtocol.SessionQueue.SendNowInterrupt);
		Assert.False(pane.HasQueue);
		Assert.False(pane.HasHeld);
		Assert.Empty(pane.QueuedRows);
	}

	[Fact]
	public async Task SendNowLabel_IntoRunningTurn_WhenStreamingProcessLive_ElseStopsRunningTurn()
	{
		using var pane = await OpenedAsync();

		await QueueIsAsync(pane, RemoteProtocol.SessionQueue.SendNowInject, Queued("q1"));
		Assert.Equal("Send now (into the running turn)", pane.QueuedRows[0].SendNowLabel);

		await QueueIsAsync(pane, RemoteProtocol.SessionQueue.SendNowInterrupt, Queued("q1"));
		Assert.Equal("Send now (stops the running turn)", pane.QueuedRows[0].SendNowLabel);

		await pane.SendNowQueuedCommand.ExecuteAsync(pane.QueuedRows[0]);
		Assert.Contains($"session.queue.sendNow:{Node}:q1", _client.Calls);
	}

	[Fact]
	public async Task StopNotice_ShowsCounts_NotWrittenToTranscript()
	{
		using var pane = await OpenedAsync();
		var entries = _client.Sessions[Node].Entries.Count;
		Workers(4);
		_client.TurnStopResult = new SessionStopResult(true, NotSent: 2, Held: 3, WorkersStopped: 4);

		await pane.StopCommand.ExecuteAsync(null);

		Assert.Equal("Stopped. 2 messages not sent, 3 held until your next message, 4 workers stopped.", pane.StopNotice);
		Assert.Equal(entries, _client.Sessions[Node].Entries.Count);
		Assert.DoesNotContain(_client.Calls, c => c.StartsWith("session.send", StringComparison.Ordinal) || c.StartsWith("turn.send", StringComparison.Ordinal));

		pane.InputText = "next";
		await pane.SendCommand.ExecuteAsync(null);
		Assert.Null(pane.StopNotice);   // gone on the next send

		Assert.Equal("Stopped.", SessionPaneViewModel.StopNoticeText(new SessionStopResult(false)));
		Assert.Equal("Stopped. 1 message not sent, 1 worker stopped.",
			SessionPaneViewModel.StopNoticeText(new SessionStopResult(true, NotSent: 1, WorkersStopped: 1)));
	}

	[Fact]
	public async Task FocusItem_QueuedState_ShowsPositionAhead()
	{
		var item = new AttentionItemDto
		{
			Id = "A1", Number = 1, Kind = AttentionKind.Ask, Status = AttentionStatus.Open, Title = "Which?", Options = [],
			CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow, QueuedAhead = 2,
		};
		_client.Attention[Node] = [item];
		using var focus = new FocusViewModel(_client, new ImmediateUiDispatcher(), NullLogger<FocusViewModel>.Instance);
		await focus.SetSessionAsync(Node);

		var card = Assert.Single(focus.Items);
		card.ReplyText = "an answer";
		Assert.True(card.IsQueued);
		Assert.Equal("Queued (2 ahead)", card.QueuedText);
		Assert.False(card.CanAnswer);
		Assert.False(card.ReplyCommand.CanExecute(null));
		Assert.Equal(0, focus.AnswerCount);

		_client.Attention[Node] = [item with { QueuedAhead = null }];
		await focus.RefreshAsync();
		Assert.False(card.IsQueued);
		Assert.True(card.CanAnswer);
		Assert.True(card.ReplyCommand.CanExecute(null));
		Assert.Equal(1, focus.AnswerCount);
	}
}
