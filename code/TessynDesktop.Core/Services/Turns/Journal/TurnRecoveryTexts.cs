using System;
using System.Collections.Generic;
using System.Linq;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>The SYSTEM lines and the resume prompts of FR.36.3 and FR.36.4, built from <see cref="Constants.TurnRecovery"/> and nothing else.</summary>
/// <remarks>Static and pure. Created by Claude.</remarks>
public static class TurnRecoveryTexts
{
	/// <summary>FR.36.3 step 3: the PC's boot after the interruption, else an orderly stop, else unexpected.</summary>
	public static string Reason(DateTime interruptedUtc, DateTimeOffset lastBootUtc, string? stoppedBy)
	{
		if (lastBootUtc.UtcDateTime > interruptedUtc.ToUniversalTime())
			return Constants.TurnRecovery.ReasonPcRestarted;
		if (string.Equals(stoppedBy, Constants.TurnRecovery.StoppedByRestart, StringComparison.Ordinal))
			return Constants.TurnRecovery.ReasonTessynRestarted;
		return Constants.TurnRecovery.ReasonStoppedUnexpectedly;
	}

	/// <summary>The clock time shown to the User: the interruption time, local.</summary>
	public static string Time(DateTime interruptedUtc) =>
		interruptedUtc.ToUniversalTime().ToLocalTime().ToString(Constants.TurnRecovery.TimeFormat, System.Globalization.CultureInfo.InvariantCulture);

	/// <summary>FR.36.3 step 5. <paramref name="why"/> null means resumed.</summary>
	public static string SystemLine(DateTime interruptedUtc, string reason, string? why, bool queuedSend, bool streaming)
	{
		var time = Time(interruptedUtc);
		string line;
		if (queuedSend)
		{
			var first = string.Format(Constants.TurnRecovery.SystemQueuedSentenceFormat, time, reason);
			line = first + (why == null
				? Constants.TurnRecovery.SystemResumingSuffix
				: string.Format(Constants.TurnRecovery.SystemNotResumedSuffixFormat, why));
		}
		else
		{
			line = why == null
				? string.Format(Constants.TurnRecovery.SystemResumedFormat, time, reason)
				: string.Format(Constants.TurnRecovery.SystemNotResumedFormat, time, reason, why);
		}

		return streaming ? line + " " + Constants.TurnRecovery.SystemStreamingSuffix : line;
	}

	/// <summary>The text of "Not resumed" for a record older than the limit.</summary>
	public static string TooOld(int maxAgeHours) => string.Format(Constants.TurnRecovery.WhyTooOldFormat, maxAgeHours);

	/// <summary>FR.36.4: the prompt of the resumed turn of <paramref name="record"/>.</summary>
	/// <param name="resumedWorkerNames">The workers of this session that are also being resumed (a supervisor), else empty.</param>
	public static string ResumePrompt(TurnJournalRecordModel record, DateTime interruptedUtc, string reason, IReadOnlyList<string> resumedWorkerNames)
	{
		var time = Time(interruptedUtc);

		if (record.State == TurnJournalState.Queued)
			return string.Format(Constants.TurnRecovery.PromptQueuedFormat, time, reason, record.Prompt);

		if (record.Origin.Kind == TurnJournalKind.BackgroundTasks)
			return string.Format(Constants.TurnRecovery.PromptBackgroundTasksFormat, time, reason,
				string.Join(Constants.TurnRecovery.ListSeparator, record.BackgroundTasks.Select(t => t.Description)));

		var prompt = string.Format(Constants.TurnRecovery.PromptBaseFormat, time, reason);

		if (record.Origin.Kind is TurnJournalKind.Schedule or TurnJournalKind.MailboxDelivery or TurnJournalKind.ElevatedOutcome)
			prompt += string.Format(Constants.TurnRecovery.PromptComposedSuffixFormat, record.Origin.ComposedPrompt ?? record.Prompt);
		else if (string.IsNullOrEmpty(record.ConversationId))
			prompt += string.Format(Constants.TurnRecovery.PromptTaskSuffixFormat, record.Prompt);

		if (resumedWorkerNames.Count > 0)
			prompt += string.Format(Constants.TurnRecovery.PromptWorkersSuffixFormat, string.Join(Constants.TurnRecovery.ListSeparator, resumedWorkerNames));

		return prompt;
	}
}
