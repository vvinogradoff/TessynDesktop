using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Serilog;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// The one place that tells the Architect and the owning session about a schedule (FR.14.15 to FR.14.18): builds the texts, posts the Focus item in the target's
/// top-level session, notifies once per new item and closes the items again. The scheduler only calls it. No method throws.
/// </summary>
/// <remarks>Created by Claude. Holds no state, so it is registered as transient.</remarks>
public sealed class ScheduleAlertService
{
	private static readonly ILogger _log = Log.ForContext<ScheduleAlertService>();

	private readonly IAttentionService _attention;
	private readonly ISessionRegistry _registry;
	// Lazy: the channels reach the Telegram bridge, which reaches back to the scheduler.
	private readonly Lazy<IUserMessageChannels> _channels;

	public ScheduleAlertService(IAttentionService attention, ISessionRegistry registry, Lazy<IUserMessageChannels> channels)
	{
		_attention = attention;
		_registry  = registry;
		_channels  = channels;
	}

	public void RaiseReview(ScheduleModel schedule) =>
		Post(schedule, Constants.Schedules.ReviewKeyFormat, AttentionKind.Ask,
			string.Format(Constants.Schedules.ReviewTitleFormat, NameOf(schedule)),
			string.Format(Constants.Schedules.ReviewBodyFormat, schedule.FireCount, Describe(schedule), schedule.ScheduleId),
			notifyAlways: false, [Constants.Schedules.KeepOption, Constants.Schedules.StopOption], Constants.Schedules.KeepOption);

	public void RaiseFailure(ScheduleModel schedule, bool refused, DateTimeOffset? nextRetry) =>
		Post(schedule, Constants.Schedules.FailureKeyFormat, AttentionKind.Alert,
			string.Format(refused ? Constants.Schedules.RefusedTitleFormat : Constants.Schedules.FailureTitleFormat, NameOf(schedule)),
			string.Format(Constants.Schedules.FailureBodyFormat, Describe(schedule), schedule.FailedAttempts, schedule.LastError, Time(nextRetry), schedule.ScheduleId),
			notifyAlways: false);

	/// <summary>Replaces the failure alert (same key) with the final one, which holds the full prompt.</summary>
	public void RaiseGivenUp(ScheduleModel schedule) =>
		Post(schedule, Constants.Schedules.FailureKeyFormat, AttentionKind.Alert,
			string.Format(Constants.Schedules.GivenUpTitleFormat, NameOf(schedule)),
			string.Format(Constants.Schedules.GivenUpBodyFormat, Describe(schedule), Constants.Schedules.RetryLimitDays, schedule.FailedAttempts, schedule.LastError,
				schedule.Kind == ScheduleKind.Cron && !schedule.IsEnded ? Constants.Schedules.GivenUpRepeatingLine : Constants.Schedules.GivenUpRemovedLine,
				schedule.Prompt),
			notifyAlways: true);

	/// <summary>A one-shot that ran out of time is not retried, so an alert that still names a next retry is closed first.</summary>
	public void RaiseTimedOut(ScheduleModel schedule)
	{
		if (schedule.Kind != ScheduleKind.Cron)
			CloseFailures(schedule, Constants.Schedules.ReplacedNote);
		Post(schedule, Constants.Schedules.TimeoutKeyFormat, AttentionKind.Alert,
			string.Format(Constants.Schedules.TimeoutTitleFormat, NameOf(schedule)),
			string.Format(Constants.Schedules.TimeoutBodyFormat, Describe(schedule), Constants.Agent.ScheduledTurnTimeoutMs / 60_000, schedule.Prompt),
			notifyAlways: false);
	}

	public void RaiseLimitReached(ScheduleModel schedule) =>
		Post(schedule, Constants.Schedules.LimitKeyFormat, AttentionKind.Alert,
			string.Format(Constants.Schedules.LimitTitleFormat, NameOf(schedule)),
			string.Format(Constants.Schedules.LimitBodyFormat, Describe(schedule), schedule.FireCount),
			notifyAlways: false);

	public void RaiseUnusableCron(ScheduleModel schedule, bool invalid) =>
		Post(schedule, Constants.Schedules.CronKeyFormat, AttentionKind.Alert,
			string.Format(Constants.Schedules.UnusableCronTitleFormat, NameOf(schedule)),
			invalid
				? string.Format(Constants.Schedules.InvalidCronBodyFormat, Describe(schedule), schedule.Prompt)
				: string.Format(Constants.Schedules.ParkedCronBodyFormat, Describe(schedule), schedule.ScheduleId, schedule.Prompt),
			notifyAlways: false);

	/// <summary>A later run succeeded: closes the alerts of the failed ones.</summary>
	public void CloseRecovered(ScheduleModel schedule, DateTimeOffset runUtc) =>
		CloseFailures(schedule, string.Format(Constants.Schedules.RecoveredNote, Time(runUtc)));

	public void CloseStopped(ScheduleModel schedule) => CloseFailures(schedule, Constants.Schedules.StoppedNote);

	public void CloseCancelled(ScheduleModel schedule) => CloseFailures(schedule, Constants.Schedules.CancelledNote);

	/// <summary>FR.14.18: one notification for the schedules removed because their session is gone; there is no session to hold a Focus item.</summary>
	public void NotifyOrphans(IReadOnlyList<ScheduleModel> removed)
	{
		var message = string.Join('\n', removed.Select(s => string.Format(Constants.Schedules.OrphanLineFormat,
			s.ScheduleId, NoteOf(s), Time(s.NextDueUtc()), Cut(s.Prompt, Constants.Schedules.PromptStartChars))));
		_ = NotifyAsync(() => _channels.Value.NotifyWithoutSessionAsync(Constants.Schedules.OrphanTitle, message));
	}

	private void Post(ScheduleModel schedule, string keyFormat, AttentionKind kind, string title, string body, bool notifyAlways,
		IReadOnlyList<string>? options = null, string? recommendation = null)
	{
		try
		{
			var node = TopLevelOf(schedule.TargetNodeId);
			if (node == null)
			{
				_log.Warning("Schedule {Id}: no session to hold the Focus item \"{Title}\"", schedule.ScheduleId, title);
				return;
			}

			var outcomes = _attention.Post(node,
			[
				new AttentionPostRequestModel
				{
					Kind = kind, Title = title, Body = body, Key = string.Format(keyFormat, schedule.ScheduleId),
					Options = options ?? [], Recommendation = recommendation,
				},
			]);
			if (notifyAlways || outcomes.Any(o => o.IsCreated))
				_ = NotifyAsync(() => _channels.Value.NotifyAsync(node, $"{title}\n{body.Split('\n')[0]}"));
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "Schedule {Id}: could not post the Focus item \"{Title}\"", schedule.ScheduleId, title);
		}
	}

	private void CloseFailures(ScheduleModel schedule, string note)
	{
		try
		{
			var node = TopLevelOf(schedule.TargetNodeId);
			if (node == null)
				return;

			string[] keys =
			[
				string.Format(Constants.Schedules.FailureKeyFormat, schedule.ScheduleId),
				string.Format(Constants.Schedules.TimeoutKeyFormat, schedule.ScheduleId),
			];
			foreach (var item in _attention.GetItems(node.NodeId).Where(i => i.Status == AttentionStatus.Open && keys.Contains(i.Key)))
				_attention.ResolveBySession(node, item.Id, AttentionStatus.Resolved, note);
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "Schedule {Id}: could not close its Focus items", schedule.ScheduleId);
		}
	}

	private async Task NotifyAsync(Func<Task<IReadOnlyList<string>>> send)
	{
		try
		{
			await send();
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "Schedules: the notification failed");
		}
	}

	/// <summary>The end of the target's supervisor chain; the target itself when it has no supervisor. Null when the target is gone.</summary>
	private SessionNodeModel? TopLevelOf(string nodeId)
	{
		var current = _registry.FindModelByNodeId(nodeId);
		if (current == null)
			return null;

		var visited = new HashSet<string>(StringComparer.Ordinal) { current.NodeId };
		while (!string.IsNullOrEmpty(current.SupervisorNodeId) && visited.Add(current.SupervisorNodeId)
		       && _registry.FindModelByNodeId(current.SupervisorNodeId) is { } supervisor)
			current = supervisor;
		return current;
	}

	private static string Describe(ScheduleModel schedule)
	{
		if (schedule.Kind == ScheduleKind.Cron)
			return string.Format(Constants.Schedules.CronDescriptionFormat, schedule.ScheduleId, NoteOf(schedule), schedule.CronExpression);

		var format = schedule.IsMailboxDelivery ? Constants.Schedules.DeliveryDescriptionFormat : Constants.Schedules.OneShotDescriptionFormat;
		return string.Format(format, schedule.ScheduleId, NoteOf(schedule), Time(schedule.FireAtUtc));
	}

	/// <summary>What a title calls the schedule: the first line of its note with its id, or the id alone.</summary>
	private static string NameOf(ScheduleModel schedule)
	{
		var note = schedule.Note.Split('\n', 2)[0].Trim();
		return note.Length == 0
			? schedule.ScheduleId
			: string.Format(Constants.Schedules.TitleNameFormat, Cut(note, Constants.Schedules.TitleNoteChars), schedule.ScheduleId);
	}

	private static string NoteOf(ScheduleModel schedule) => string.IsNullOrEmpty(schedule.Note) ? Constants.Schedules.NoNote : schedule.Note;

	private static string Time(DateTimeOffset? at) =>
		at?.UtcDateTime.ToString(Constants.Schedules.DisplayTimeFormat, CultureInfo.InvariantCulture) ?? "none";

	private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
}
