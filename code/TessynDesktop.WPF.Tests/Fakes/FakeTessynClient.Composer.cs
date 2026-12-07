using TessynDesktop.Client;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.Tests.Fakes;

/// <summary>The package J2 part of <see cref="FakeTessynClient"/>: drafts and autocomplete (turn.send with its J2 flags lives in the main part). Records its calls like the rest.</summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class FakeTessynClient
{
	/// <summary>The drafts of the fake daemon, by session.</summary>
	public Dictionary<string, string> DraftTexts { get; } = [];

	/// <summary>When set, <see cref="DraftSetAsync"/> throws it (<see cref="DraftChangedConflict"/> is the daemon's answer to a stale revision).</summary>
	public Exception? DraftSetException { get; set; }

	/// <summary>What <see cref="AutocompleteSuggestAsync"/> answers.</summary>
	public AutocompleteSuggestResult AutocompleteAnswer { get; set; } = new(RemoteProtocol.Composer.AutocompleteModes.None, 0, 0, true, []);

	/// <summary>The error the daemon answers a <c>draft.set</c> with when its <c>baseRevision</c> is stale.</summary>
	public static TessynRpcException DraftChangedConflict() => new(RemoteProtocol.ErrorCodes.DaemonError, "Draft changed");

	/// <summary>The revision the fake reports for a draft text: stable for equal text, <see cref="RemoteProtocol.Composer.EmptyDraftRevision"/> for none.</summary>
	public static string RevisionOf(string? text) =>
		string.IsNullOrEmpty(text) ? RemoteProtocol.Composer.EmptyDraftRevision : "rev-" + text.Length + "-" + text.GetHashCode();

	/// <summary>When set, <see cref="DraftGetAsync"/> waits for it before it reads the draft (the user types while the read is pending).</summary>
	public TaskCompletionSource? DraftGetGate { get; set; }

	public async Task<DraftGetResult> DraftGetAsync(string nodeId, CancellationToken cancellationToken = default)
	{
		Record($"draft.get:{nodeId}");
		DraftTexts.TryGetValue(nodeId, out var text);   // read before the gate: a slow answer is an old one, as on a real connection
		if (DraftGetGate != null)
			await DraftGetGate.Task;

		return new DraftGetResult(text ?? string.Empty, RevisionOf(text));
	}

	public Task<DraftSetResult> DraftSetAsync(string nodeId, string text, string? baseRevision = null, CancellationToken cancellationToken = default)
	{
		Record($"draft.set:{nodeId}:{baseRevision ?? "-"}");
		if (DraftSetException != null)
			throw DraftSetException;

		DraftTexts.TryGetValue(nodeId, out var current);
		if (baseRevision != null && baseRevision != RevisionOf(current))
			throw DraftChangedConflict();

		if (text.Length == 0)
			DraftTexts.Remove(nodeId);
		else
			DraftTexts[nodeId] = text;
		return Task.FromResult(new DraftSetResult(RevisionOf(text)));
	}

	/// <summary>The reply drafts of the fake daemon, by (session, item).</summary>
	public Dictionary<(string NodeId, string ItemId), string> ReplyDraftTexts { get; } = [];

	/// <summary>Items the fake daemon refuses reply drafts for, as it does for an unknown or closed item (-32602).</summary>
	public HashSet<(string NodeId, string ItemId)> ClosedReplyItems { get; } = [];

	/// <summary>When set, <see cref="ReplyDraftSetAsync"/> throws it.</summary>
	public Exception? ReplyDraftSetException { get; set; }

	/// <summary>The question values of the reply drafts of the fake daemon (FR.23.37), by (session, item).</summary>
	public Dictionary<(string NodeId, string ItemId), IReadOnlyList<AttentionQuestionAnswerParams>> ReplyDraftQuestions { get; } = [];

	private string ReplyRevisionOf(string nodeId, string itemId)
	{
		ReplyDraftTexts.TryGetValue((nodeId, itemId), out var text);
		return ReplyDraftQuestions.TryGetValue((nodeId, itemId), out var questions)
			? "rev-q-" + (text ?? string.Empty).GetHashCode() + "-" + string.Join(";", questions.Select(q => q.Number + "=" + q.Value + "[" + string.Join(",", q.Choices ?? []) + "]")).GetHashCode()
			: RevisionOf(text);
	}

	public Task<DraftGetResult> ReplyDraftGetAsync(string nodeId, string itemId, CancellationToken cancellationToken = default)
	{
		Record($"draft.get:{nodeId}:{itemId}");
		if (ClosedReplyItems.Contains((nodeId, itemId)))
			throw new TessynRpcException(RemoteProtocol.ErrorCodes.InvalidParams, "'itemId' is not an open item of the session");

		ReplyDraftTexts.TryGetValue((nodeId, itemId), out var text);
		ReplyDraftQuestions.TryGetValue((nodeId, itemId), out var kept);
		return Task.FromResult(new DraftGetResult(text ?? string.Empty, ReplyRevisionOf(nodeId, itemId), kept));
	}

	public Task<DraftSetResult> ReplyDraftSetAsync(string nodeId, string itemId, string text, string? baseRevision = null, IReadOnlyList<AttentionQuestionAnswerParams>? questions = null, CancellationToken cancellationToken = default)
	{
		Record($"draft.set:{nodeId}:{itemId}:{baseRevision ?? "-"}");
		if (ReplyDraftSetException != null)
			throw ReplyDraftSetException;
		if (ClosedReplyItems.Contains((nodeId, itemId)))
			throw new TessynRpcException(RemoteProtocol.ErrorCodes.InvalidParams, "'itemId' is not an open item of the session");

		if (baseRevision != null && baseRevision != ReplyRevisionOf(nodeId, itemId))
			throw DraftChangedConflict();

		if (text.Length == 0)
			ReplyDraftTexts.Remove((nodeId, itemId));
		else
			ReplyDraftTexts[(nodeId, itemId)] = text;
		if (questions == null)
			ReplyDraftQuestions.Remove((nodeId, itemId));
		else
			ReplyDraftQuestions[(nodeId, itemId)] = questions;
		return Task.FromResult(new DraftSetResult(ReplyRevisionOf(nodeId, itemId)));
	}

	public Task<DraftDeleteResult> DraftDeleteAsync(string nodeId, CancellationToken cancellationToken = default)
	{
		Record($"draft.delete:{nodeId}");
		return Task.FromResult(new DraftDeleteResult(DraftTexts.Remove(nodeId)));
	}

	/// <summary>When set, answers <see cref="AutocompleteSuggestAsync"/> instead of <see cref="AutocompleteAnswer"/> (text and caret are passed; it may wait to model a slow daemon).</summary>
	public Func<string, int, Task<AutocompleteSuggestResult>>? AutocompleteHandler { get; set; }

	public Task<AutocompleteSuggestResult> AutocompleteSuggestAsync(string nodeId, string text, int caret, CancellationToken cancellationToken = default)
	{
		Record($"autocomplete.suggest:{nodeId}:{caret}");
		return AutocompleteHandler?.Invoke(text, caret) ?? Task.FromResult(AutocompleteAnswer);
	}

	/// <summary>The channels last registered with <see cref="ClientRegisterAsync"/> (empty: unregistered).</summary>
	public IReadOnlyList<string> RegisteredPresents { get; private set; } = [];

	public Task<ClientRegisterResult> ClientRegisterAsync(IReadOnlyList<string> presents, CancellationToken cancellationToken = default)
	{
		Record("client.register:" + string.Join(",", presents));
		RegisteredPresents = [.. presents];
		return Task.FromResult(new ClientRegisterResult(true));
	}

	/// <summary>The values passed to <see cref="ClientSetPresenceAsync"/>, in order.</summary>
	public List<bool> PresenceReports { get; } = [];

	public Task<ClientRegisterResult> ClientSetPresenceAsync(bool away, CancellationToken cancellationToken = default)
	{
		Record("client.setPresence:" + away);
		lock (PresenceReports)
			PresenceReports.Add(away);

		return Task.FromResult(new ClientRegisterResult(true));
	}

	/// <summary>The ids passed to <see cref="NotificationAckAsync"/>, in order.</summary>
	public List<string> AckedNotifications { get; } = [];

	/// <summary>The session ids passed to <see cref="NotificationSoundAckAsync"/>, in order.</summary>
	public List<string> AckedSounds { get; } = [];

	public Task<NotificationAckResult> NotificationAckAsync(string notificationId, CancellationToken cancellationToken = default)
	{
		Record("notification.ack:" + notificationId);
		AckedNotifications.Add(notificationId);
		return Task.FromResult(new NotificationAckResult(true));
	}

	public Task<NotificationAckResult> NotificationSoundAckAsync(string nodeId, CancellationToken cancellationToken = default)
	{
		Record("notification.ack.sound:" + nodeId);
		AckedSounds.Add(nodeId);
		return Task.FromResult(new NotificationAckResult(true));
	}

	/// <summary>Delivers a <c>notification.raised</c> as the daemon would publish it.</summary>
	public void RaiseNotification(string title, string message, string? nodeId = null, string notificationId = "notification-1") =>
		RaiseNotification(
			RemoteProtocol.Notifications.RaisedEvent,
			new NotificationRaisedPayload(notificationId, nodeId, title, message, RemoteProtocol.Notifications.UserNotificationKind, DateTimeOffset.UtcNow));
}
