using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.Client;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.Rendering;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.State;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Tests;

/// <summary>
/// TC.DS.57 to TC.DS.73 (FR.6.20, FR.6.25.6 to 6.25.9; Architect 2026-11-25): after the user opens a session the input box takes the keyboard focus, or, when Focus is tabbed with the
/// Session view and the session has open items once they loaded, Focus comes forward. Pane level (a fake layout) and routes (tree, Recent, Tags, new session, restore).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class SessionOpenFocusTests : IDisposable
{
	private readonly FakeTessynClient _client = new();
	private readonly FakeShellLayout _layout = new() { FocusTabbedWithSession = true };
	private readonly CapturingLogger<SessionPaneViewModel> _log = new();
	private readonly List<bool> _requests = [];
	private readonly SessionPaneViewModel _pane;

	public SessionOpenFocusTests()
	{
		var ui = new ImmediateUiDispatcher();
		_pane = new SessionPaneViewModel(
			_client, new FakeTranscriptSurface(), new MarkdigEntryRenderer(new UrlPolicy()), new FakeUrlLauncher(), ui, new SwitchLatencyTracker(NullLogger<SwitchLatencyTracker>.Instance),
			_log, Constants.Limits.MaxCachedTranscripts,
			new FocusViewModel(_client, ui, NullLogger<FocusViewModel>.Instance), null, new MediaPreviewPolicy())
		{
			ShellLayout = _layout,
		};
		_pane.InputFocusRequested += (_, onlyWhenActive) => _requests.Add(onlyWhenActive);
	}

	public void Dispose() => _pane.Dispose();

	private static AttentionItemDto Item(int number, AttentionKind kind, AttentionStatus status = AttentionStatus.Open) =>
		new() { Id = "A" + number, Number = number, Kind = kind, Status = status, Title = "Item " + number, CreatedUtc = DateTimeOffset.UnixEpoch };

	private void Seed(string id, params AttentionItemDto[] items)
	{
		_client.Sessions[id] = FakeSession.WithEntries(2, "Session " + id);
		_client.Attention[id] = [.. items];
	}

	private async Task Open(string id, SessionOpenIntent intent = SessionOpenIntent.User)
	{
		await _pane.OpenAsync(id, null, intent);
		await _pane.Focus.WhenIdleAsync();
	}

	private int FocusSwitches => _layout.BroughtForward.Count(p => p == Constants.DockedShell.FocusPanelId);

	private int SwitchLines => _log.Messages.Count(m => m.Contains("open Focus items, Focus brought forward"));

	// ---------------------------------------------------------------- input focus (TC.DS.57 to 62, 66, 72, 73)

	[Fact]
	public async Task AUserOpen_NoOpenItems_RequestsTheInputFocus_NotOnlyWhenActive()
	{
		Seed("a");
		await Open("a");

		Assert.Equal([false], _requests);
		Assert.Equal(0, FocusSwitches);
	}

	[Fact]
	public async Task ABackgroundOpen_AgentCreatedSessionsJumpsAndBack_RequestsNothing()
	{
		Seed("a", Item(1, AttentionKind.Ask));
		await Open("a", SessionOpenIntent.Background);

		Assert.Empty(_requests);
		Assert.Empty(_layout.BroughtForward);
	}

	[Fact]
	public async Task ADefaultIntentOpen_WhatAJumpOrBackUses_NoFocusNoSwitch()
	{
		Seed("a");
		Seed("b", Item(1, AttentionKind.Ask));
		await Open("a");
		_requests.Clear();
		await _pane.OpenAsync("b");
		await _pane.Focus.WhenIdleAsync();

		Assert.Empty(_requests);
		Assert.Equal(0, FocusSwitches);
	}

	[Fact]
	public async Task ReopeningTheShownSession_IsNotAnOpen()
	{
		Seed("a");
		await Open("a");
		await Open("a");

		Assert.Single(_requests);
	}

	[Fact]
	public async Task TheInputHiddenWhenTheSessionIsShown_NoRequest()
	{
		Seed("a");
		var gate = new TaskCompletionSource();
		_client.AttentionListGates["a"] = gate;
		await _pane.OpenAsync("a", null, SessionOpenIntent.User);
		_layout.FocusTabbedWithSession = true;
		_pane.IsInputCollapsed = true;
		_pane.IsCommandBarVisible = true;   // collapsed with the command bar shown: no input box (FR.12.29)
		gate.SetResult();
		await _pane.Focus.WhenIdleAsync();

		Assert.False(_pane.ShowInputBox);
		Assert.Empty(_requests);
	}

	[Fact]
	public async Task StartupRestore_RequestsTheFocusOnlyWhileTheWindowIsActive_AndNeverSwitchesToFocus()
	{
		Seed("a", Item(1, AttentionKind.Ask));
		await Open("a", SessionOpenIntent.Restore);

		Assert.Equal([true], _requests);
		Assert.Equal(0, FocusSwitches);
	}

	[Fact]
	public async Task FocusNotTabbedWithTheSessionView_NoSwitch_TheInputBoxTakesTheFocusAtOnce()
	{
		_layout.FocusTabbedWithSession = false;
		Seed("a", Item(1, AttentionKind.Critical));
		var gate = new TaskCompletionSource();
		_client.AttentionListGates["a"] = gate;
		await _pane.OpenAsync("a", null, SessionOpenIntent.User);

		Assert.Equal([false], _requests);   // without waiting for the Focus items

		gate.SetResult();
		await _pane.Focus.WhenIdleAsync();
		Assert.Single(_requests);
		Assert.Equal(0, FocusSwitches);
	}

	[Fact]
	public async Task FocusClosed_NothingReopensIt()
	{
		_layout.FocusTabbedWithSession = false;
		_layout.Close(Constants.DockedShell.FocusPanelId);
		Seed("a", Item(1, AttentionKind.Ask));
		await Open("a");

		Assert.Equal(0, FocusSwitches);
		Assert.False(_layout.IsOpen(Constants.DockedShell.FocusPanelId));
		Assert.Single(_requests);
	}

	// ---------------------------------------------------------------- auto-Focus (TC.DS.63 to 65, 67 to 71)

	[Theory]
	[InlineData(AttentionKind.Critical)]
	[InlineData(AttentionKind.Ask)]
	[InlineData(AttentionKind.Todo)]
	[InlineData(AttentionKind.Alert)]
	public async Task EachCountedKind_BringsFocusForwardOnce_LogsIt_AndTakesNoInputFocus(AttentionKind kind)
	{
		Seed("a", Item(1, kind));
		await Open("a");

		Assert.Equal(1, FocusSwitches);
		Assert.Equal(1, SwitchLines);
		Assert.Empty(_requests);
	}

	[Fact]
	public async Task DecidedOnly_ClosedOnly_AndNothingAtAll_StayOnTheSessionView_WithTheInputFocus()
	{
		Seed("decided", Item(1, AttentionKind.Decided));
		Seed("closed", Item(1, AttentionKind.Ask, AttentionStatus.Answered), Item(2, AttentionKind.Todo, AttentionStatus.Dismissed));
		Seed("none");

		await Open("decided");
		await Open("closed");
		await Open("none");

		Assert.Equal(0, FocusSwitches);
		Assert.Equal(3, _requests.Count);
	}

	[Fact]
	public async Task ItemsArrivingLater_AnAnswerOrARefresh_NeverSwitch()
	{
		Seed("a");
		await Open("a");
		Assert.Single(_requests);

		_client.Attention["a"].Add(Item(1, AttentionKind.Ask));
		await _pane.Focus.RefreshAsync();
		_client.RaiseNotification(RemoteProtocol.Events.AttentionChanged, new AttentionChangedPayload("a", new AttentionSummaryDto()));
		await _pane.Focus.WhenIdleAsync();

		Assert.Equal(1, _pane.FocusBadge);
		Assert.Equal(0, FocusSwitches);
		Assert.Single(_requests);
	}

	[Fact]
	public async Task WhileTheItemsLoad_NothingHappens_ThenTheSwitchHappensOnce()
	{
		Seed("a", Item(1, AttentionKind.Ask));
		var gate = new TaskCompletionSource();
		_client.AttentionListGates["a"] = gate;
		await _pane.OpenAsync("a", null, SessionOpenIntent.User);
		Assert.Equal(0, FocusSwitches);
		Assert.Empty(_requests);

		gate.SetResult();
		await _pane.Focus.WhenIdleAsync();
		Assert.Equal(1, FocusSwitches);
		Assert.Equal(1, SwitchLines);
		Assert.Empty(_requests);
	}

	[Fact]
	public async Task AFailedLoad_NeverSwitches_AStaleSessionNeverSwitches()
	{
		Seed("a", Item(1, AttentionKind.Ask));
		_client.AttentionListException = new InvalidOperationException("boom");
		await Open("a");
		Assert.Equal(0, FocusSwitches);

		_client.AttentionListException = null;
		await _pane.Focus.RefreshAsync();
		Assert.Equal(0, FocusSwitches);

		Seed("b", Item(1, AttentionKind.Ask));
		Seed("c");
		var gate = new TaskCompletionSource();
		_client.AttentionListGates["b"] = gate;
		await _pane.OpenAsync("b", null, SessionOpenIntent.User);
		await _pane.OpenAsync("c", null, SessionOpenIntent.User);
		gate.SetResult();
		await _pane.Focus.WhenIdleAsync();
		Assert.Equal(0, FocusSwitches);
	}

	[Fact]
	public async Task TheFocusTabAlreadySelected_NoOpenItems_ReturnsToTheSessionView_AndTheInputBoxTakesTheFocus()
	{
		_layout.FocusSelectedWithSession = true;
		Seed("a");
		await Open("a");

		Assert.Contains(Constants.DockedShell.SessionPanelId, _layout.BroughtForward);
		Assert.Equal(0, FocusSwitches);
		Assert.Equal([false], _requests);
	}

	[Fact]
	public async Task EachOpenOfASessionWithItems_ChecksAgain_BackAndForth()
	{
		Seed("a", Item(1, AttentionKind.Ask));
		Seed("b");
		await Open("a");
		await Open("b");
		await Open("a");

		Assert.Equal(2, FocusSwitches);
		Assert.Single(_requests);
	}

	// ---------------------------------------------------------------- routes (TC.DS.58, 61, 72)

	private sealed class NoFolders : IFolderPicker
	{
		public Task<string?> PickAsync(string title) => Task.FromResult<string?>(null);
	}

	private sealed class Routes : IDisposable
	{
		private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-open-focus-tests-" + Guid.NewGuid().ToString("N"));
		private readonly TreeBuilder _b = new();
		private readonly ImmediateUiDispatcher _ui = new();
		private readonly FakeDialogPresenter _presenter = new();

		public FakeTessynClient Client { get; } = new();

		public List<bool> Requests { get; } = [];

		public MainViewModel Main { get; private set; } = null!;

		public SessionListsHost Host { get; private set; } = null!;

		public void Dispose()
		{
			Host?.Recent.Dispose();
			Host?.Tags.Dispose();
			TestDirectory.Delete(_root);
		}

		public async Task StartAsync(string? lastSelected = null)
		{
			Client.Directories = [_b.Directory("d1", "Repo", [], _b.Session("s1", "Top"), _b.Session("s2", "Second"))];
			foreach (var id in new[] { "s1", "s2", "s3", "N" })
				Client.Sessions[id] = FakeSession.WithEntries(3, "Session " + id);
			Client.CreateSessionHandler = (anchor, name) =>
			{
				Client.Directories = [_b.Directory("d1", "Repo", [], _b.Session("s1", "Top"), _b.Session("s2", "Second"), _b.Session("N", name))];
				Client.TreeVersion++;
				return new CreateSessionResult(_b.Session("N", name), anchor, null);
			};

			var store = new JsonClientStateStore(new AppPaths(_root), NullLogger<JsonClientStateStore>.Instance, TimeSpan.FromMilliseconds(10));
			await store.LoadAsync();
			if (lastSelected != null)
				store.Update(s => s.LastSelectedNodeId = lastSelected);

			var locator = new ScriptedLocator();
			locator.Results.Enqueue(new DaemonDiscoveryResult(DaemonDiscoveryStatus.Found, new DaemonEndpoint(new Uri("http://127.0.0.1:1/tdcp"), "t", "r", 1)));
			var connection = new ConnectionViewModel(locator, new FixedClientFactory(Client), _ui, NullLogger<ConnectionViewModel>.Instance, TimeSpan.FromMilliseconds(5));
			Main = new MainViewModel(
				connection,
				c => new TreeViewModel(c, _ui, NullLogger<TreeViewModel>.Instance, TimeSpan.Zero,
					new TreeOperations(c, new DialogService(_presenter, _ui), new NoFolders(), NullLogger<TreeOperations>.Instance)),
				c =>
				{
					var pane = new SessionPaneViewModel(c, new FakeTranscriptSurface(), new MarkdigEntryRenderer(new UrlPolicy()), new FakeUrlLauncher(), _ui,
						new SwitchLatencyTracker(NullLogger<SwitchLatencyTracker>.Instance), NullLogger<SessionPaneViewModel>.Instance);
					pane.InputFocusRequested += (_, onlyWhenActive) => Requests.Add(onlyWhenActive);
					return pane;
				},
				store,
				NullLogger<MainViewModel>.Instance);
			Host = new SessionListsHost(connection, Main, _ui, NullLoggerFactory.Instance);

			await Main.StartAsync(CancellationToken.None);
			await Main.Tree!.WhenIdleAsync();
			await Main.Session!.WhenIdleAsync();
		}

		/// <summary>Waits until the session <paramref name="id"/> is shown and loaded (the open itself runs on after the selection returned), then the Focus items.</summary>
		public async Task SettledAsync(string id)
		{
			for (var i = 0; i < 200 && !(Main.Session!.NodeId == id && Main.Session.IsSessionReady && !Main.Session.IsLoading); i++)
				await Task.Delay(25);

			await Main.Session!.WhenIdleAsync();
			await Main.Session.Focus.WhenIdleAsync();
		}

		public void AcceptDialog() => _presenter.Answer = d => { d.AcceptCommand.Execute(null); return Task.CompletedTask; };
	}

	[Fact]
	public async Task ATreeSelection_RequestsTheInputFocus()
	{
		using var routes = new Routes();
		await routes.StartAsync();

		routes.Main.Tree!.SelectNodeById("s2");
		await routes.SettledAsync("s2");

		Assert.Equal([false], routes.Requests);
	}

	[Fact]
	public async Task RecentAndTagsPicks_GoThroughTheSameRoute_AndASessionTheTreeDoesNotKnowToo()
	{
		using var routes = new Routes();
		await routes.StartAsync();

		routes.Host.Open("s1", "Top");
		await routes.SettledAsync("s1");
		routes.Host.Open("s3", "Not in the tree");
		await routes.SettledAsync("s3");

		Assert.Equal([false, false], routes.Requests);
	}

	[Fact]
	public async Task StartupRestore_AsksToFocusOnlyWhileTheWindowIsActive()
	{
		using var routes = new Routes();
		await routes.StartAsync("s1");
		await routes.SettledAsync("s1");

		Assert.Equal("s1", routes.Main.Session!.NodeId);
		Assert.Equal([true], routes.Requests);
	}

	[Fact]
	public async Task ASessionCreatedFromTheTree_TakesTheFocusAfterItsDialogClosed()
	{
		using var routes = new Routes();
		await routes.StartAsync();
		routes.AcceptDialog();

		await routes.Main.Tree!.Operations!.AddSessionAsync(routes.Main.Tree.FindNode("d1"));
		await routes.SettledAsync("N");

		Assert.Equal("N", routes.Main.Session.NodeId);
		Assert.Equal([false], routes.Requests);
	}

	[Fact]
	public async Task ASessionAnAgentCreatesInTheBackground_IsNeitherSelectedNorFocused()
	{
		using var routes = new Routes();
		await routes.StartAsync();

		routes.Client.TreeVersion++;   // tree.changed: a refresh of the rows only
		await routes.Main.Tree!.RefreshAsync();
		await routes.Main.Session!.WhenIdleAsync();

		Assert.Empty(routes.Requests);
		Assert.Null(routes.Main.Session.NodeId);
	}

	[Fact]
	public async Task TheTreeFollowingThePane_AfterAJumpOrBack_IsNotAnOpenOfItsOwn()
	{
		using var routes = new Routes();
		await routes.StartAsync();
		routes.Main.Tree!.SelectNodeById("s1");
		await routes.SettledAsync("s1");
		routes.Requests.Clear();

		routes.Main.Tree.SelectNodeById("s1");   // the session is already shown
		await routes.SettledAsync("s1");

		Assert.Empty(routes.Requests);
	}
}
