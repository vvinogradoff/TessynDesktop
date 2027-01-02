using System;
using System.Collections.Generic;
using System.Linq;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>The labels, lines and result texts of Stop and the queue (FR.12.38-FR.12.40, FR.15.25), and the classification of a turn's source.</summary>
/// <remarks>Created by Claude</remarks>
public static class TurnQueueTexts
{
	public static string FirstLine(string text)
	{
		var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? string.Empty;
		return line.Length <= Constants.Stop.FirstLineMaxChars ? line : line[..Constants.Stop.FirstLineMaxChars];
	}

	/// <summary>A slash command is run by the CLI as a turn of its own; anything else may go into a running turn (FR.12.41).</summary>
	public static bool MayJoin(string text) => !text.TrimStart().StartsWith('/');

	/// <summary>The kind and label of a turn from its source and origin; <paramref name="sessionName"/> looks up a supervisor's name.</summary>
	public static (TurnQueueKind Kind, string Label, bool ReleasesHold) Classify(TurnSource source, TurnOriginModel? origin, Func<string, string?> sessionName)
	{
		var kind = origin?.Kind;
		if (source == TurnSource.User)
			return (TurnQueueKind.User, Constants.Stop.LabelYou, true);
		if (source == TurnSource.Web)
			return (TurnQueueKind.Web, Constants.Stop.LabelWeb, true);
		if (source == TurnSource.Telegram)
			return (TurnQueueKind.Telegram, Constants.Stop.LabelTelegram, true);

		if (kind is TurnJournalKind.MailboxDelivery or TurnJournalKind.ElevatedOutcome)
			return (TurnQueueKind.WorkerResults, Constants.Stop.LabelWorkerResults, false);
		if (kind == TurnJournalKind.Schedule || (source == TurnSource.Scheduled && kind == null))
			return (TurnQueueKind.Schedule, Constants.Stop.LabelSchedule, false);

		if (origin?.SupervisorNodeId is { } supervisorId)
		{
			// Only a message a supervisor sends itself releases a hold, not a later pipeline stage or a resumed turn.
			var releases = source == TurnSource.Orchestrated
				&& kind is TurnJournalKind.WorkerSendWait or TurnJournalKind.WorkerSendAsync or TurnJournalKind.WorkerSpawn;
			return (TurnQueueKind.Supervisor, $"'{sessionName(supervisorId) ?? Constants.Stop.UnknownSupervisor}'", releases);
		}

		return source == TurnSource.Orchestrated
			? (TurnQueueKind.Supervisor, $"'{Constants.Stop.UnknownSupervisor}'", false)
			: (TurnQueueKind.User, Constants.Stop.LabelYou, false);
	}

	public static string FocusLabel(IEnumerable<string> itemIds) => $"{Constants.Stop.LabelFocus} {string.Join(", ", itemIds)}";

	/// <summary><c>&lt;source&gt; "&lt;first line&gt;"</c> of each ticket, in queue order.</summary>
	public static string Listing(IReadOnlyList<TurnTicket> tickets) =>
		string.Join("; ", tickets.Select(t => $"{t.Label} \"{t.FirstLine}\""));

	public static string NotSentLine(IReadOnlyList<TurnTicket> tickets) =>
		$"{Constants.Stop.StoppedPrefix} {NotSent(tickets)}";

	public static string WorkerLine(string supervisorName, IReadOnlyList<TurnTicket> tickets)
	{
		var head = $"{Constants.Stop.StoppedPrefix} by '{supervisorName}' being stopped";
		return tickets.Count == 0 ? head : $"{head}. {NotSent(tickets)}";
	}

	private static string NotSent(IReadOnlyList<TurnTicket> tickets) => $"Not sent ({tickets.Count}): {Listing(tickets)}";

	public static string StopResultText(string name, string nodeId, SessionStopOutcome outcome)
	{
		if (!outcome.TurnCancelled && outcome.NotSent == 0 && outcome.WorkersStopped == 0 && !outcome.ProcessKilled)
			return $"Nothing to stop in '{name}' ({nodeId}): no turn running or queued, no worker running.";

		var parts = new List<string>();
		if (outcome.TurnCancelled)
			parts.Add("running turn cancelled");
		if (outcome.NotSent > 0)
			parts.Add($"{outcome.NotSent} queued message(s) not sent");
		if (outcome.WorkersStopped > 0)
			parts.Add($"{outcome.WorkersStopped} worker(s) stopped");
		parts.Add("deliveries held until its next message");
		return $"Stopped '{name}' ({nodeId}): {string.Join("; ", parts)}.";
	}

	public static string CancelledText(string name) => $"Cancelled: '{name}' was stopped.";
}
