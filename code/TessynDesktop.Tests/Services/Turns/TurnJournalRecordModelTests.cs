using System;
using System.Collections.Generic;
using System.Text.Json;
using TessynDesktop.Models;
using Xunit;

namespace TessynDesktop.Tests.Services.Turns;

/// <summary>TC.RCV persistence: the journal record round-trips through readable JSON with enums as names (FR.36.1, FR.36.2).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnJournalRecordModelTests
{
	private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

	private static TurnJournalRecordModel Sample() => new()
	{
		TurnId = "t1",
		NodeId = "node-1",
		SessionFile = @"C:\data\sessions\s1.txt",
		DaemonRunId = "run-a",
		StartedAtUtc = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc),
		UpdatedAtUtc = new DateTime(2026, 12, 4, 10, 5, 0, DateTimeKind.Utc),
		State = TurnJournalState.Running,
		Path = TurnJournalPath.StreamingRedirect,
		TurnSource = TurnSource.Orchestrated,
		Origin = new TurnOriginModel
		{
			Kind = TurnJournalKind.WorkerPipeline,
			SupervisorNodeId = "sup",
			WorkerName = "w1",
			Detail = "brief",
			ComposedPrompt = "composed",
			Note = "note",
			PipelineRemainingStages = ["stage 2", "stage 3"],
			PipelineOutputFormat = "markdown",
		},
		Prompt = "do it",
		ModelId = "sonnet",
		Effort = "high",
		ProfileId = "profile_2",
		EngineId = "claude",
		ConversationId = "abc-123",
		TranscriptPosition = 4096,
		Processes = [new TurnJournalProcessModel { Pid = 42, StartTimeUtc = new DateTime(2026, 12, 4, 10, 0, 1, DateTimeKind.Utc), ProcessKind = ProcessKind.CodexHost }],
		ResumeAttempt = 1,
		StoppedBy = Constants.TurnRecovery.StoppedByRestart,
		BackgroundTasks = [new TurnJournalBackgroundTaskModel { Id = "bg1", Description = "npm run watch" }],
	};

	[Fact]
	public void Record_RoundTripsThroughJson()
	{
		var json = JsonSerializer.Serialize(Sample(), Options);
		var back = JsonSerializer.Deserialize<TurnJournalRecordModel>(json, Options)!;

		Assert.Equal(JsonSerializer.Serialize(Sample(), Options), JsonSerializer.Serialize(back, Options));
		Assert.Equal(TurnJournalPath.StreamingRedirect, back.Path);
		Assert.Equal(TurnSource.Orchestrated, back.TurnSource);
		Assert.Equal(TurnJournalKind.WorkerPipeline, back.Origin.Kind);
		Assert.Equal(["stage 2", "stage 3"], back.Origin.PipelineRemainingStages);
		Assert.Equal(ProcessKind.CodexHost, back.Processes[0].ProcessKind);
		Assert.Equal(42, back.Processes[0].Pid);
		Assert.Equal("restart", back.StoppedBy);
		Assert.Equal("npm run watch", back.BackgroundTasks[0].Description);
		Assert.Equal(DateTimeKind.Utc, back.StartedAtUtc.Kind);
	}

	[Fact]
	public void Record_WritesEnumsAsNames()
	{
		var json = JsonSerializer.Serialize(Sample(), Options);

		Assert.Contains("\"State\": \"Running\"", json);
		Assert.Contains("\"Path\": \"StreamingRedirect\"", json);
		Assert.Contains("\"TurnSource\": \"Orchestrated\"", json);
		Assert.Contains("\"Kind\": \"WorkerPipeline\"", json);
		Assert.Contains("\"ProcessKind\": \"CodexHost\"", json);
	}

	[Fact]
	public void Origin_OnlyKindIsRequired()
	{
		var back = JsonSerializer.Deserialize<TurnOriginModel>("{\"Kind\":\"Schedule\"}")!;

		Assert.Equal(TurnJournalKind.Schedule, back.Kind);
		Assert.Null(back.SupervisorNodeId);
		Assert.Null(back.PipelineRemainingStages);
	}

	[Fact]
	public void ResumedSource_HasWireValueResumed()
	{
		Assert.Equal("resumed", EntrySources.Resumed);
		Assert.Equal("resumed", EntrySources.FromTurnSource(TurnSource.Resumed));
		Assert.Equal("resumed", EntrySources.Resolve("USER", "resumed", "[Resumed] text"));
	}

	[Fact]
	public void Settings_DefaultsAndLimits()
	{
		var settings = new AppSettingsModel();

		Assert.True(settings.ResumeInterruptedTurns);
		Assert.Equal(24, settings.ResumeMaxAgeHours);
		Assert.Equal(1, settings.ResumeMaxAttempts);
		Assert.Equal((1, 720), (Constants.TurnRecovery.MinResumeMaxAgeHours, Constants.TurnRecovery.MaxResumeMaxAgeHours));
		Assert.Equal((1, 5), (Constants.TurnRecovery.MinResumeMaxAttempts, Constants.TurnRecovery.MaxResumeMaxAttempts));
	}

	[Fact]
	public void Constants_TextsAreAsciiAndFormat()
	{
		Assert.Equal("turn-journal", Constants.TurnRecovery.FolderName);
		Assert.Equal((120, 5, 15), (Constants.TurnRecovery.OrphanWaitSeconds, Constants.TurnRecovery.CodexSettleSeconds, Constants.TurnRecovery.StartDelaySeconds));
		Assert.Equal("[Interrupted] This turn stopped at 09:30 because the PC restarted. Resuming it.",
			string.Format(Constants.TurnRecovery.SystemResumedFormat, "09:30", Constants.TurnRecovery.ReasonPcRestarted));
		Assert.Equal("[Interrupted] This turn stopped at 09:30 because Tessyn restarted. Not resumed: it is older than 24 hours. Send a message to continue.",
			string.Format(Constants.TurnRecovery.SystemNotResumedFormat, "09:30", Constants.TurnRecovery.ReasonTessynRestarted, string.Format(Constants.TurnRecovery.WhyTooOldFormat, 24)));
		Assert.StartsWith("[Resumed] Your previous turn was interrupted at 09:30 because Tessyn stopped unexpectedly. Continue where you left off.",
			string.Format(Constants.TurnRecovery.PromptBaseFormat, "09:30", Constants.TurnRecovery.ReasonStoppedUnexpectedly));

		var texts = new List<string>
		{
			Constants.TurnRecovery.SystemResumedFormat, Constants.TurnRecovery.SystemNotResumedFormat, Constants.TurnRecovery.SystemQueuedSentenceFormat,
			Constants.TurnRecovery.SystemResumingSuffix, Constants.TurnRecovery.SystemNotResumedSuffixFormat, Constants.TurnRecovery.SystemStreamingSuffix,
			Constants.TurnRecovery.PromptBaseFormat, Constants.TurnRecovery.PromptTaskSuffixFormat, Constants.TurnRecovery.PromptComposedSuffixFormat,
			Constants.TurnRecovery.PromptWorkersSuffixFormat, Constants.TurnRecovery.PromptQueuedFormat, Constants.TurnRecovery.PromptBackgroundTasksFormat,
			Constants.TurnRecovery.ReasonPcRestarted, Constants.TurnRecovery.ReasonTessynRestarted, Constants.TurnRecovery.ReasonStoppedUnexpectedly,
			Constants.TurnRecovery.WhyOffInSettings, Constants.TurnRecovery.WhyTooOldFormat, Constants.TurnRecovery.WhyAttemptCapReached, Constants.TurnRecovery.WhySessionGone,
		};
		foreach (var text in texts)
			Assert.All(text, c => Assert.True(c < 128, $"non-ASCII character in: {text}"));
	}
}
