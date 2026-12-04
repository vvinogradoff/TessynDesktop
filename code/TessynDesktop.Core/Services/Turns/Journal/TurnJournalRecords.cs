using System;
using System.IO;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>Builds the journal record of a turn from what the turn services know when it starts (FR.36.2).</summary>
/// <remarks>Static and pure apart from reading the transcript's size. Created by Claude.</remarks>
public static class TurnJournalRecords
{
	/// <summary>The origin of a turn whose caller gave none: what the source alone says.</summary>
	public static TurnOriginModel DefaultOrigin(TurnSource source) => new()
	{
		Kind = source switch
		{
			TurnSource.Scheduled    => TurnJournalKind.Schedule,
			TurnSource.Orchestrated => TurnJournalKind.WorkerSendWait,
			_                       => TurnJournalKind.User,
		},
	};

	/// <summary>A record for a turn that starts now, or (<paramref name="state"/> queued) waits for its session's turn lock.</summary>
	public static TurnJournalRecordModel Create(ISessionFileService files, SessionNodeModel node, string prompt, TurnSource source, TurnOriginModel? origin,
		TurnJournalPath path, TurnJournalState state, string? modelId, string? effort, string? engineId, string? conversationId)
	{
		var effectiveOrigin = origin ?? DefaultOrigin(source);
		return new TurnJournalRecordModel
		{
			NodeId             = node.NodeId,
			SessionFile        = node.FileName,
			State              = state,
			Path               = path,
			TurnSource         = source,
			Origin             = effectiveOrigin,
			Prompt             = prompt,
			ModelId            = modelId,
			Effort             = effort,
			EngineId           = engineId,
			ConversationId     = effectiveOrigin.ResumeConversationId ?? conversationId,
			TranscriptPosition = TranscriptLength(files, node),
			ResumeAttempt      = effectiveOrigin.ResumeAttempt,
		};
	}

	private static long TranscriptLength(ISessionFileService files, SessionNodeModel node)
	{
		try
		{
			var info = new FileInfo(files.GetFullPath(node.FileName));
			return info.Exists ? info.Length : 0;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return 0;
		}
	}
}
