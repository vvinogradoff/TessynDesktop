using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TessynDesktop.Client;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.Switch;

namespace TessynDesktop.WPF.ViewModels;

/// <summary>
/// The Focus view of the selected session (FR.23): its open Attention Items, newest first, with answering ("Send answers", per-card
/// Reply) and dismissing through the Remote API (<c>attention.list</c>, <c>attention.reply</c>, <c>attention.dismiss</c>). It follows
/// <c>attention.changed</c> events of its own session and reloads after a client resync. References on items are handed to the owner
/// (the session pane) through <see cref="RefActivated"/>. It serves one session at a time and leaves room for a cross-session list:
/// nothing here depends on the transcript. The text of every reply box is a draft kept by the daemon (FR.23.19): written through <c>draft.set</c> with the
/// item id a moment after typing stops (the <see cref="DraftSynchronizer"/> of the composer, over the reply endpoint), read again when a card shows, merged with
/// what another client wrote, and dropped when the reply is sent or the item closes.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class FocusViewModel : ObservableObject, IDisposable
{
	private readonly ITessynClient _client;
	private readonly IUiDispatcher _ui;
	private readonly ILogger<FocusViewModel> _logger;
	private readonly IElevatedRunLauncher? _elevatedLauncher;
	private readonly IClipboardWriter? _clipboard;
	private readonly TimeProvider _time;
	private readonly Dictionary<(string NodeId, string ItemId), FocusReplyDraft> _drafts = new();
	private readonly ConcurrentDictionary<string, IReadOnlyList<AttentionQuestionAnswerParams>?> _questionSnapshots = new();
	private readonly Dictionary<string, FocusItemViewModel> _byId = new(StringComparer.OrdinalIgnoreCase);
	private bool _applyingReply;

	private int _token;
	private Task _refreshTask = Task.CompletedTask;
	private bool _refreshRunning;
	private bool _refreshPending;
	private bool _firstLoadDue;

	[ObservableProperty]
	private string? _nodeId;

	[ObservableProperty]
	private string? _error;

	[ObservableProperty]
	private int _openCount;

	[ObservableProperty]
	private int _answerCount;

	/// <param name="elevatedLauncher">Starts the process of an approved elevated run (FR.32.16); without one the card's Run as administrator says so instead of starting anything.</param>
	/// <param name="clipboard">Receives the text of the card's Copy command button.</param>
	/// <param name="time">The clock of the elevated-run cards (elapsed time, the 2 s output refresh); tests pass a manual one.</param>
	public FocusViewModel(ITessynClient client, IUiDispatcher ui, ILogger<FocusViewModel> logger,
		IElevatedRunLauncher? elevatedLauncher = null, IClipboardWriter? clipboard = null, TimeProvider? time = null)
	{
		_client = client;
		_ui = ui;
		_logger = logger;
		_elevatedLauncher = elevatedLauncher;
		_clipboard = clipboard;
		_time = time ?? TimeProvider.System;
		ReplySync = new DraftSynchronizer(
			(key, ct) => _client.ReplyDraftGetAsync(NodeOf(key), ItemOf(key), ct),
			(key, text, baseRevision) => _client.ReplyDraftSetAsync(NodeOf(key), ItemOf(key), text, baseRevision, questions: _questionSnapshots.GetValueOrDefault(key)),
			logger, Constants.ComposerLimits.DraftSaveDelay, hasPayload: key => _questionSnapshots.GetValueOrDefault(key) != null);
		ReplySync.Merged += OnReplyMerged;
		_client.NotificationReceived += OnNotification;
		_client.Resynced += OnResynced;
	}

	/// <summary>Writes the reply drafts to the daemon; the app flushes it at exit. Its keys join a node id and an item id.</summary>
	public DraftSynchronizer ReplySync { get; }

	private const char KeySeparator = '\n';

	public static string KeyOf(string nodeId, string itemId) => nodeId + KeySeparator + itemId;

	private static string NodeOf(string key) => key[..key.IndexOf(KeySeparator)];

	private static string ItemOf(string key) => key[(key.IndexOf(KeySeparator) + 1)..];

	/// <summary>The open items of the session that can carry an answer (open and Decided), newest first. The view shows them split in <see cref="OpenItems"/> and <see cref="DecidedItems"/>.</summary>
	public ObservableCollection<FocusItemViewModel> Items { get; } = [];

	/// <summary>The open items other than Decided and not in progress, newest first (FR.23.14, FR.23.42).</summary>
	public ObservableCollection<FocusItemViewModel> OpenItems { get; } = [];

	/// <summary>The Running group (FR.23.42): the approved elevated runs in progress (FR.23.41), oldest first. Not counted, not among <see cref="OpenItems"/>, not in "Send answers".</summary>
	public ObservableCollection<FocusItemViewModel> RunningItems { get; } = [];

	public bool HasRunning => RunningItems.Count > 0;

	public string RunningHeader => string.Format(Constants.Texts.RunningHeaderFormat, RunningItems.Count);

	/// <summary>The open Decided items, newest first: the collapsed "Decisions (n)" expander (FR.23.14).</summary>
	public ObservableCollection<FocusItemViewModel> DecidedItems { get; } = [];

	/// <summary>The closed items (answered, resolved, dismissed), newest closed first: the "Closed (n)" expander (FR.23.14).</summary>
	public ObservableCollection<FocusItemViewModel> ClosedItems { get; } = [];

	private readonly Dictionary<string, FocusItemViewModel> _closedById = new(StringComparer.OrdinalIgnoreCase);

	public bool HasDecisions => DecidedItems.Count > 0;

	public bool HasClosed => ClosedItems.Count > 0;

	public string DecisionsHeader => string.Format(Constants.Texts.DecisionsHeaderFormat, DecidedItems.Count);

	public string ClosedHeader => string.Format(Constants.Texts.ClosedHeaderFormat, ClosedItems.Count);

	/// <summary>Closed expander: collapsed for every session and each time Focus is selected, left alone by refreshes (FR.23.14).</summary>
	[ObservableProperty]
	private bool _isClosedExpanded;

	/// <summary>Decisions expander: collapsed by default (FR.23.14).</summary>
	[ObservableProperty]
	private bool _isDecisionsExpanded;

	/// <summary>Focus was selected: the Closed expander collapses again (FR.23.14).</summary>
	public void OnFocusSelected() => IsClosedExpanded = false;

	/// <summary>A reference of an item was activated (the argument is the reference); the owner jumps, previews or opens it.</summary>
	public event EventHandler<AttentionRefDto>? RefActivated;

	/// <summary>A url reference was sent to the system browser (FR.26.9: Ctrl+click or the menu entry); the owner opens it without routing.</summary>
	public event EventHandler<AttentionRefDto>? RefSystemActivated;

	/// <summary>A path written in a card's title or body was activated (FR.23.30); the owner asks the daemon to preview it.</summary>
	public event EventHandler<FocusPathRequest>? PathActivated;

	/// <summary>A file reference was opened in the OS default app (Ctrl+Shift+click or its menu entry, FR.26.10).</summary>
	public event EventHandler<AttentionRefDto>? RefExternalActivated;

	/// <summary>
	/// Raised once after the items of a newly shown session loaded successfully (argument: its node id), with <see cref="OpenCount"/> already set (FR.6.25.1). Not raised
	/// when that first load failed, nor for later refreshes (FR.23.16 live updates), nor when the session changed again before the load finished.
	/// </summary>
	public event EventHandler<string>? SessionLoaded;

	public bool HasItems => Items.Count > 0;

	/// <summary>A session is shown: the Focus panel shows its items; without one it shows <see cref="Constants.Texts.NoFocusSession"/>.</summary>
	public bool HasSession => NodeId != null;

	/// <summary>The badge of the Focus panel's tab shows whenever there is something open (FR.23.13).</summary>
	public bool IsBadgeVisible => OpenCount > 0;

	partial void OnNodeIdChanged(string? value) => OnPropertyChanged(nameof(HasSession));

	partial void OnOpenCountChanged(int value) => OnPropertyChanged(nameof(IsBadgeVisible));

	/// <summary>True when there is nothing open: the view shows <see cref="Constants.Texts.NoOpenItems"/>.</summary>
	public bool IsEmpty => OpenItems.Count == 0;

	public string SendAnswersText => AnswerCount > 0 ? $"Send answers ({AnswerCount})" : "Send answers";

	/// <summary>Completes when no refresh is running.</summary>
	public Task WhenIdleAsync() => _refreshTask;

	/// <summary>Shows the items of a session.</summary>
	public Task SetSessionAsync(string nodeId)
	{
		if (nodeId == NodeId)
			return RequestRefresh();

		SaveDrafts();
		_token++;
		NodeId = nodeId;
		_firstLoadDue = true;
		Error = null;
		IsClosedExpanded = false;
		IsDecisionsExpanded = false;
		ClearItems();
		return RequestRefresh();
	}

	/// <summary>Stops showing a session.</summary>
	public void Clear()
	{
		SaveDrafts();
		_token++;
		NodeId = null;
		_firstLoadDue = false;
		Error = null;
		ClearItems();
	}

	public Task RefreshAsync() => RequestRefresh();

	private Task RequestRefresh()
	{
		_refreshPending = true;
		if (!_refreshRunning)
		{
			_refreshRunning = true;
			_refreshTask = RunRefreshLoopAsync();
		}

		return _refreshTask;
	}

	private async Task RunRefreshLoopAsync()
	{
		try
		{
			while (_refreshPending)
			{
				_refreshPending = false;
				await RefreshCoreAsync(_token);
			}
		}
		finally
		{
			_refreshRunning = false;
		}
	}

	private async Task RefreshCoreAsync(int token)
	{
		var id = NodeId;
		if (id == null)
			return;

		try
		{
			var result = await _client.AttentionListAsync(id);
			if (token != _token)
				return;

			Apply(id, result.Items);
			if (_firstLoadDue)
			{
				_firstLoadDue = false;
				SessionLoaded?.Invoke(this, id);
			}
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Loading the Focus items of {NodeId} failed", id);
			if (token == _token)
			{
				Error = "Could not load the Focus items: " + ex.Message;
				_firstLoadDue = false;   // a failed first load never switches views, and a later refresh is not a first load (FR.6.25.1)
			}
		}
	}

	private void Apply(string nodeId, IReadOnlyList<AttentionItemDto> dtos)
	{
		Error = null;
		var open = dtos
			.Where(d => d.Status == AttentionStatus.Open)
			.OrderByDescending(d => d.CreatedUtc)
			.ThenByDescending(d => d.Number)
			.ToList();

		var wanted = new List<FocusItemViewModel>(open.Count);
		foreach (var dto in open)
		{
			if (_byId.TryGetValue(dto.Id, out var existing))
			{
				var wasQueued = existing.IsQueued;
				existing.Update(dto);
				wanted.Add(existing);
				if (wasQueued && !existing.IsQueued && !existing.IsElevatedRun)
					_ = ReconcileReopenedReplyAsync(existing);   // a Stop or Remove dropped the queued answers: the daemon kept them as the draft
				continue;
			}

			var item = new FocusItemViewModel(dto, this, nodeId);
			if (_drafts.Remove((nodeId, dto.Id), out var draft))
			{
				SetReplyQuietly(item, draft.Text);   // a quick return: what was typed before the pane left, until the daemon's text arrives
				if (draft.Questions != null)
					item.TryRestoreQuestions(draft.Questions);
			}

			_byId[dto.Id] = item;
			wanted.Add(item);
			if (!item.IsElevatedRun)
				_ = ReconcileReplyAsync(item);   // the card of an elevated run has no reply box and no draft
		}

		// Sync in place (no Clear): a card the user is typing into keeps its focus across refreshes.
		foreach (var gone in Items.Where(i => !wanted.Contains(i)).ToList())
		{
			Items.Remove(gone);
			_byId.Remove(gone.Id);
			gone.Elevated?.Dispose();
			if (!gone.IsElevatedRun)
				KeepOrDiscardGoneReply(nodeId, gone);
		}

		for (var i = 0; i < wanted.Count; i++)
		{
			if (i < Items.Count && ReferenceEquals(Items[i], wanted[i]))
				continue;

			var from = Items.IndexOf(wanted[i]);
			if (from >= 0)
				Items.Move(from, i);
			else
				Items.Insert(i, wanted[i]);
		}

		Regroup();
		ApplyClosed(dtos);

		RaiseCountsChanged();
		_logger.LogInformation("Focus: {Count} open item(s) for {NodeId}", Items.Count, nodeId);
		_logger.LogInformation("Focus: {Closed} closed item(s) for {NodeId}", ClosedItems.Count, nodeId);
	}

	/// <summary>
	/// Splits the open items in the Running group (an elevated run in progress, oldest first, FR.23.42), the open cards and the Decisions, and sets the badge count, which skips
	/// the Running group (FR.23.41).
	/// </summary>
	private void Regroup()
	{
		SyncList(RunningItems, Items.Where(i => i.IsInProgress).OrderBy(i => i.Elevated!.Run.CreatedUtc).ThenBy(i => i.Number).ToList());
		SyncList(OpenItems, Items.Where(i => !i.IsInProgress && i.Kind != AttentionKind.Decided).ToList());
		SyncList(DecidedItems, Items.Where(i => !i.IsInProgress && i.Kind == AttentionKind.Decided).ToList());
		OpenCount = OpenItems.Count;
	}

	/// <summary>A card moved into or out of the Running group because its run changed status (<c>elevated.changed</c>, FR.23.42): the groups and the counts follow at once.</summary>
	internal void OnProgressChanged(FocusItemViewModel item)
	{
		if (!_byId.TryGetValue(item.Id, out var tracked) || !ReferenceEquals(tracked, item) || !Items.Contains(item))
			return;   // a card that is still being built, or one that left the list

		Regroup();
		RaiseCountsChanged();
	}

	/// <summary>Closed items, newest closed first. Cards are rebuilt from the daemon's data; they hold no reply text.</summary>
	private void ApplyClosed(IReadOnlyList<AttentionItemDto> dtos)
	{
		var closed = dtos
			.Where(d => d.Status != AttentionStatus.Open)
			.OrderByDescending(d => d.ClosedUtc ?? d.UpdatedUtc)
			.ThenByDescending(d => d.Number)
			.ToList();

		var wanted = new List<FocusItemViewModel>(closed.Count);
		var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var dto in closed)
		{
			keep.Add(dto.Id);
			if (_closedById.TryGetValue(dto.Id, out var existing))
			{
				existing.Update(dto);   // the expanded state of the body survives
				wanted.Add(existing);
				continue;
			}

			var card = new FocusItemViewModel(dto, this, NodeId ?? string.Empty);
			_closedById[dto.Id] = card;
			wanted.Add(card);
		}

		foreach (var id in _closedById.Keys.Where(k => !keep.Contains(k)).ToList())
		{
			_closedById.Remove(id, out var removed);
			removed?.Elevated?.Dispose();
		}

		SyncList(ClosedItems, wanted);
	}

	private static void SyncList(ObservableCollection<FocusItemViewModel> target, List<FocusItemViewModel> wanted)
	{
		foreach (var gone in target.Where(i => !wanted.Contains(i)).ToList())
			target.Remove(gone);

		for (var i = 0; i < wanted.Count; i++)
		{
			if (i < target.Count && ReferenceEquals(target[i], wanted[i]))
				continue;

			var from = target.IndexOf(wanted[i]);
			if (from >= 0)
				target.Move(from, i);
			else
				target.Insert(i, wanted[i]);
		}
	}

	private void ClearItems()
	{
		foreach (var card in _byId.Values.Concat(_closedById.Values))
			card.Elevated?.Dispose();
		Items.Clear();
		OpenItems.Clear();
		RunningItems.Clear();
		DecidedItems.Clear();
		ClosedItems.Clear();
		_closedById.Clear();
		_byId.Clear();
		OpenCount = 0;
		AnswerCount = 0;
		RaiseCountsChanged();
	}

	private void SaveDrafts()
	{
		if (NodeId == null)
			return;

		foreach (var item in Items)
		{
			if (!string.IsNullOrWhiteSpace(item.ReplyText) || item.HasChangedQuestions)
				_drafts[(NodeId, item.Id)] = new FocusReplyDraft(item.ReplyText, item.BuildDraftAnswers());

			_ = ReplySync.FlushAsync(KeyOf(NodeId, item.Id));   // leaving the session: what is still waiting goes to the daemon now
		}
	}

	/// <summary>
	/// A card left the list. Unsent text is never dropped for that: the list may be short for a moment (an unreadable ledger, a failed refresh) and the card may come back.
	/// The text is written to the daemon now and kept in the local cache for the card's return; if the item really closed, the daemon refuses the write (-32602) or deletes the draft.
	/// A card without text has nothing to lose, so its waiting empty write is dropped.
	/// </summary>
	private void KeepOrDiscardGoneReply(string nodeId, FocusItemViewModel gone)
	{
		var key = KeyOf(nodeId, gone.Id);
		if (string.IsNullOrWhiteSpace(gone.ReplyText) && !gone.HasChangedQuestions)
		{
			DiscardDraft(key);
			return;
		}

		_drafts[(nodeId, gone.Id)] = new FocusReplyDraft(gone.ReplyText, gone.BuildDraftAnswers());
		_questionSnapshots[key] = gone.BuildDraftAnswers();
		ReplySync.Schedule(key, gone.ReplyText);
		_ = ReplySync.FlushAsync(key);
	}

	/// <summary>Writes every pending reply draft (the app calls it at exit, and after a lost connection returns).</summary>
	public Task FlushDraftsAsync() => ReplySync.FlushAllAsync();

	/// <summary>Shows reply text without saving it as a draft (it came from the daemon or the local cache, or the reply was sent).</summary>
	private void SetReplyQuietly(FocusItemViewModel item, string text)
	{
		_applyingReply = true;
		try
		{
			item.ReplyText = text;
		}
		finally
		{
			_applyingReply = false;
		}
	}

	/// <summary>Reads the daemon's reply draft of a card and merges it with what is in the box.</summary>
	private async Task ReconcileReplyAsync(FocusItemViewModel item)
	{
		DraftLoad load;
		try
		{
			load = await ReplySync.LoadAsync(KeyOf(item.NodeId, item.Id)).ConfigureAwait(false);
		}
		catch (TessynRpcException ex) when (ex.Code == RemoteProtocol.ErrorCodes.InvalidParams)
		{
			return;   // the item is closed or gone: there is no draft to read
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Reading the reply draft of {ItemId} failed", item.Id);
			return;
		}

		_ui.Post(() => ApplyRemoteReply(item, load));
	}

	/// <summary>
	/// A queued item is open again: its box was emptied when the answers were sent, so the daemon's draft is taken as it is (a merge would read the empty box as a
	/// deletion of what was sent). Text typed since is kept.
	/// </summary>
	private async Task ReconcileReopenedReplyAsync(FocusItemViewModel item)
	{
		var key = KeyOf(item.NodeId, item.Id);
		DraftLoad load;
		try
		{
			ReplySync.Forget(key);
			load = await ReplySync.LoadAsync(key).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Reading the reply draft of the reopened item {ItemId} failed", item.Id);
			return;
		}

		_ui.Post(() =>
		{
			if (item.NodeId != NodeId || !_byId.TryGetValue(item.Id, out var current) || !ReferenceEquals(current, item))
				return;

			if (load.Questions is { Count: > 0 } kept)
				item.TryRestoreQuestions(kept);
			if (item.ReplyText.Length == 0 && load.Text.Length > 0)
				SetReplyQuietly(item, load.Text);
		});
	}

	private void ApplyRemoteReply(FocusItemViewModel item, DraftLoad load)
	{
		if (item.NodeId != NodeId || !_byId.TryGetValue(item.Id, out var current) || !ReferenceEquals(current, item))
			return;

		if (load.Questions is { Count: > 0 } kept && !item.HasChangedQuestions)
			item.TryRestoreQuestions(kept);   // the other client's answers; a card the user already changed here keeps its own values

		var local = item.ReplyText;
		if (local == load.Text)
			return;

		var key = KeyOf(item.NodeId, item.Id);
		var dirty = load.PreviousBase == null ? local.Length > 0 : local != load.PreviousBase;
		if (!dirty)
		{
			ReplySync.Discard(key);   // a write still waiting would put the older text back over the one just read
			SetReplyQuietly(item, load.Text);
			return;
		}

		var merged = DraftMerge.Merge(local, load.Text, load.PreviousBase);
		if (merged != local)
			item.ReplyText = merged;   // saved with the revision just read
	}

	/// <summary>A conflicting write was merged with the daemon's newer text: the box shows the merge unless the user typed on since.</summary>
	private void OnReplyMerged(object? sender, DraftMerged merged) => _ui.Post(() =>
	{
		var node = NodeOf(merged.NodeId);
		if (node != NodeId || !_byId.TryGetValue(ItemOf(merged.NodeId), out var item) || item.ReplyText != merged.Sent)
			return;

		SetReplyQuietly(item, merged.Merged);
	});

	/// <summary>The kind, in lower case (<c>critical</c>, <c>ask</c>, <c>todo</c>, <c>alert</c>), of the most severe open item that is not Decided: the colour of the Focus badge (FR.23.13). Empty without one.</summary>
	public string TopOpenKind => OpenItems.Count == 0 ? string.Empty : OpenItems.Min(i => i.Kind).ToString().ToLowerInvariant();

	private void RaiseCountsChanged()
	{
		OnPropertyChanged(nameof(TopOpenKind));
		AnswerCount = Items.Count(i => i.CanBeSent && !i.IsInProgress);
		OnPropertyChanged(nameof(HasRunning));
		OnPropertyChanged(nameof(RunningHeader));
		OnPropertyChanged(nameof(HasItems));
		OnPropertyChanged(nameof(IsEmpty));
		OnPropertyChanged(nameof(HasDecisions));
		OnPropertyChanged(nameof(DecisionsHeader));
		OnPropertyChanged(nameof(HasClosed));
		OnPropertyChanged(nameof(ClosedHeader));
		SendAnswersCommand.NotifyCanExecuteChanged();
	}

	partial void OnAnswerCountChanged(int value) => OnPropertyChanged(nameof(SendAnswersText));

	/// <summary>A reply box changed: the "Send answers" count follows and the text is saved as the item's draft (unless it came from the daemon).</summary>
	internal void OnReplyTextChanged(FocusItemViewModel item)
	{
		AnswerCount = Items.Count(i => i.CanBeSent && !i.IsInProgress);
		SendAnswersCommand.NotifyCanExecuteChanged();
		ScheduleDraft(item);
	}

	/// <summary>A card's "I'm ready to send answers" changed: the "Send answers" count and button follow (FR.23.45).</summary>
	internal void OnReadyChanged()
	{
		AnswerCount = Items.Count(i => i.CanBeSent && !i.IsInProgress);
		SendAnswersCommand.NotifyCanExecuteChanged();
	}

	/// <summary>A question of a card changed (an answer, a Reset): the values are saved as the item's draft with its note (FR.23.37).</summary>
	internal void OnQuestionChanged(FocusItemViewModel item) => ScheduleDraft(item);

	private void ScheduleDraft(FocusItemViewModel item)
	{
		if (_applyingReply || item.NodeId != NodeId || !_byId.ContainsKey(item.Id))
			return;

		var key = KeyOf(item.NodeId, item.Id);
		_questionSnapshots[key] = item.BuildDraftAnswers();
		ReplySync.Schedule(key, item.ReplyText);
	}

	/// <summary>Forgets what waits to be written for a key, text and question values.</summary>
	private void DiscardDraft(string key)
	{
		ReplySync.Discard(key);
		_questionSnapshots.TryRemove(key, out _);
	}

	/// <summary>The card of an elevated run (FR.23.32) for an item of this view; when the run becomes final the item list is read again (the item closes).</summary>
	internal ElevatedRunCardViewModel CreateElevatedCard(ElevatedRunDto run, string nodeId) =>
		new(run, nodeId, _client, _elevatedLauncher, _clipboard, _ui, _logger, _time, () => _ui.Post(() => _ = RequestRefresh()));

	internal void ActivatePath(FocusItemViewModel item, string path, bool external = false) =>
		PathActivated?.Invoke(this, new FocusPathRequest(item.NodeId, item.Id, path, item.IsClosed, external));

	internal void ActivateRefExternal(FocusRefViewModel reference) => RefExternalActivated?.Invoke(this, reference.Reference);

	internal void ActivateRef(FocusRefViewModel reference) => RefActivated?.Invoke(this, reference.Reference);

	internal void ActivateRefInSystemBrowser(FocusRefViewModel reference) => RefSystemActivated?.Invoke(this, reference.Reference);

	private bool CanSendAnswers() => NodeId != null && AnswerCount > 0;

	/// <summary>Sends every non-empty reply box, and every ticked questionnaire card (FR.23.45), as one answer set (the daemon builds the single prompt and starts the turn).</summary>
	[RelayCommand(CanExecute = nameof(CanSendAnswers))]
	private Task SendAnswersAsync() => SendAsync(Items.Where(i => i.CanBeSent && !i.IsInProgress).ToList());

	internal Task ReplyAsync(FocusItemViewModel item) => SendAsync([item]);

	private async Task SendAsync(IReadOnlyList<FocusItemViewModel> cards)
	{
		var id = NodeId;
		if (id == null || cards.Count == 0)
			return;

		try
		{
			Error = null;
			var answers = cards.Select(c => new AttentionAnswerParams(c.Id, c.ReplyText.Trim(), c.BuildAnswers())).ToList();
			var result = await _client.AttentionReplyAsync(id, answers);
			if (id != NodeId)
				return;

			foreach (var card in cards.Where(c => result.AnsweredIds.Contains(c.Id, StringComparer.OrdinalIgnoreCase)))
			{
				SetReplyQuietly(card, string.Empty);
				DiscardDraft(KeyOf(id, card.Id));   // sent: nothing to keep (the daemon deletes the stored draft when the item closes)
			}

			await RequestRefresh();
			if (result.SkippedIds.Count > 0 && id == NodeId)
				Error = "Not sent: " + string.Join(", ", result.SkippedIds) + " (already closed or blank).";
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "attention.reply failed for {NodeId}", id);
			Error = "Sending the answers failed: " + ex.Message;
		}
	}

	/// <summary>Closes an item without an answer (Dismiss / Got it).</summary>
	internal async Task DismissAsync(FocusItemViewModel item)
	{
		var id = NodeId;
		if (id == null)
			return;

		try
		{
			Error = null;
			await _client.AttentionDismissAsync(id, item.Id);
			SetReplyQuietly(item, string.Empty);   // closed: the unsent text goes with the item (the refresh that removes the card must not keep it)
			DiscardDraft(KeyOf(id, item.Id));
			if (id == NodeId)
				await RequestRefresh();
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "attention.dismiss failed for {NodeId}", id);
			Error = "Dismissing failed: " + ex.Message;
		}
	}

	private void OnNotification(object? sender, RemoteNotification notification)
	{
		if (notification.Method == RemoteProtocol.Composer.DraftChangedEvent)
		{
			OnDraftChanged(notification);
			return;
		}

		if (notification.TryGetElevatedChanged(out var elevated))
		{
			OnElevatedChanged(elevated);
			return;
		}

		if (notification.TryGetSessionQueueChanged(out var queueChanged))
		{
			_ui.Post(() =>
			{
				if (queueChanged.NodeId == NodeId)
					_ = RequestRefresh();   // the queue position of answered items moves with the queue (FR.12.40)
			});
			return;
		}

		if (notification.Method != RemoteProtocol.Events.AttentionChanged)
			return;

		var payload = notification.Params.Deserialize<AttentionChangedPayload>(TdcpJsonOptions.Default);
		if (payload != null)
			_ui.Post(() =>
			{
				if (payload.NodeId == NodeId)
					_ = RequestRefresh();
			});
	}

	/// <summary>
	/// An elevated run changed status (tdcp-spec 10.A13): every card of that run (the requester's and the supervisor's) reads the run again, so it moves between its states
	/// without waiting for the item list; a final status or a run this view does not know yet reads the list too (the item closes or appears).
	/// </summary>
	private void OnElevatedChanged(ElevatedChangedPayload payload) => _ui.Post(() =>
	{
		var cards = Items.Concat(ClosedItems).Where(i => i.Elevated != null && string.Equals(i.Elevated.Id, payload.RequestId, StringComparison.Ordinal)).ToList();
		foreach (var card in cards)
			_ = card.Elevated!.RefreshAsync();

		if (NodeId != null && (cards.Count == 0 && payload.NodeId == NodeId || ElevatedRunText.IsFinal(payload.Status) && cards.Count > 0))
			_ = RequestRefresh();
	});

	/// <summary>The reply draft of an item changed (another client, or this one's own write echoing back): the card reads it again unless the revision is the one known here.</summary>
	private void OnDraftChanged(RemoteNotification notification)
	{
		if (!notification.TryGetDraftChanged(out var payload) || payload.ItemId == null)
			return;   // the composer draft is the session pane's

		_ui.Post(() =>
		{
			if (payload.NodeId != NodeId || !_byId.TryGetValue(payload.ItemId, out var item))
				return;

			var key = KeyOf(payload.NodeId, payload.ItemId);
			if (ReplySync.IsKnownRevision(key, payload.Revision))
				return;

			_ = ReconcileReplyAsync(item);
		});
	}

	private void OnResynced(object? sender, ResyncedEventArgs e) => _ui.Post(() =>
	{
		if (NodeId == null)
			return;

		_ = RequestRefresh();
		_ = ReplySync.FlushAllAsync();   // what a lost connection kept from being written goes out now
		foreach (var item in Items.Where(i => !i.IsElevatedRun).ToList())
			_ = ReconcileReplyAsync(item);   // draft events may have been lost
	});

	public void Dispose()
	{
		_client.NotificationReceived -= OnNotification;
		_client.Resynced -= OnResynced;
		foreach (var card in _byId.Values.Concat(_closedById.Values))
			card.Elevated?.Dispose();
		ReplySync.Merged -= OnReplyMerged;
		ReplySync.Dispose();
	}
}
