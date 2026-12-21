using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Turns;
using Xunit;

namespace TessynDesktop.Tests.Services.Stop;

/// <summary>
/// The queue side of Send now when the engine takes the message into the running turn (FR.12.40), with a fake that says it did, the compaction guard,
/// and the other Stop entry points.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class SendNowQueueTests : IDisposable
{
	private readonly StopTestEnv _env = new();

	public void Dispose() => _env.Dispose();

	/// <summary>A streaming session with a turn running in its live process.</summary>
	private async Task<SessionNodeModel> RunningStreaming()
	{
		var node = _env.Session("S");
		node.IsStreamingMode = true;
		_env.Streaming.Script((_, ct) => Task.Delay(Timeout.Infinite, ct));
		_env.TurnSends.Send(node, "long task", TurnEngineHarness.Chosen(), null);
		await Waits.Until(() => _env.Streaming.Sends.Count == 1);
		return node;
	}

	private string IdOf(SessionNodeModel node, int index) => _env.Queue.Waiting(node.NodeId)[index].Id;

	[Fact]
	public async Task SendNow_Injected_NoStop_EntriesPerSource_FocusAnswered_OrderKept_ChangePublished()
	{
		var node = await RunningStreaming();
		_env.Streaming.InjectResult = true;
		_env.TurnSends.Send(node, "typed one\nmore", TurnEngineHarness.Chosen(), null);
		await _env.WaitQueued(node, 1);
		await Waits.Until(() => _env.Lines(node, Constants.SessionFile.RoleUser).Count == 2); // the typed entry is written just after its place is taken
		_env.Sends.Send(node, "web one", null);
		await _env.WaitQueued(node, 2);
		var ask = _env.Ask(node, "Which?");
		var reply = _env.Replies.Reply(node, [new AttentionAnswerParams(ask, "blue")], null);
		Assert.True(reply.TurnStarted);
		await _env.WaitQueued(node, 3);
		_env.Sends.Send(node, "stays", null);
		await _env.WaitQueued(node, 4);
		var changes = _env.Bus.QueueChanges(node.NodeId);

		// The typed message is in the transcript already: a SYSTEM line, no second USER entry.
		Assert.Equal("injected", await _env.Stop.SendNowAsync(node.NodeId, IdOf(node, 0)));
		Assert.Contains("[Sent now] into the running turn: \"typed one\"", _env.Lines(node, Constants.SessionFile.RoleSystem));
		Assert.Single(_env.Lines(node, Constants.SessionFile.RoleUser).Where(l => l.StartsWith("typed one", StringComparison.Ordinal)));
		Assert.True(_env.Bus.QueueChanges(node.NodeId) > changes);

		Assert.Equal("injected", await _env.Stop.SendNowAsync(node.NodeId, IdOf(node, 0)));
		Assert.Contains("web one (sent during the turn)", _env.Lines(node, Constants.SessionFile.RoleUser));

		var focusText = _env.Queue.Waiting(node.NodeId)[0].Request.Text;
		Assert.Equal("injected", await _env.Stop.SendNowAsync(node.NodeId, IdOf(node, 0)));
		// The session file is read back with the platform's line ends.
		Assert.Contains(focusText.ReplaceLineEndings("\n") + " (sent during the turn)",
			_env.Lines(node, Constants.SessionFile.RoleUser).Select(l => l.ReplaceLineEndings("\n")));
		await Waits.Until(() => _env.Attention.GetItems(node.NodeId).Single(i => i.Id == ask).Status == AttentionStatus.Answered);

		Assert.Equal("stays", Assert.Single(_env.Queue.Waiting(node.NodeId)).FirstLine);
		Assert.Equal(["typed one\nmore", "web one", focusText], _env.Streaming.Injections.Select(i => i.Message));
		Assert.Empty(_env.Streaming.Stopped);
		Assert.Single(_env.Streaming.Sends);
		Assert.Null(node.HeldSinceUtc);
		Assert.Empty(_env.StoppedLines(node));
		await _env.StopNow(node);
	}

	/// <summary>Send now and Stop write while the running turn writes; no entry may be lost to a file sharing violation.</summary>
	[Fact]
	public async Task ConcurrentAppendsToOneSessionFile_AllLand()
	{
		var node = _env.Session("S");

		await Task.WhenAll(Enumerable.Range(0, 100).Select(i =>
			Task.Run(() => _env.Files.AppendMessage(node.FileName, Constants.SessionFile.RoleSystem, $"line {i}")))).Within();

		Assert.Equal(100, _env.Lines(node, Constants.SessionFile.RoleSystem).Count);
	}

	[Fact]
	public async Task SendNow_DuringACompaction_DoesNotInject_StopsAndSends()
	{
		var node = await RunningStreaming();
		_env.Streaming.InjectResult = true;
		_env.Sends.Send(node, "urgent", null);
		await _env.WaitQueued(node, 1);

		using (_env.Queue.Compacting(node.NodeId))
		{
			Assert.Equal("interrupt", _env.Stop.GetQueue(node.NodeId).SendNow);
			Assert.Equal("interrupted", await _env.Stop.SendNowAsync(node.NodeId, IdOf(node, 0)));
		}

		Assert.Empty(_env.Streaming.Injections);
		Assert.Contains(node.NodeId, _env.Streaming.Stopped);
		await Waits.Until(() => _env.Process.Launches.Any(l => l.Message.Contains("urgent", StringComparison.Ordinal)));
	}

	[Fact]
	public async Task ACompaction_IsMarkedInTheQueueWhileItRuns()
	{
		var node = _env.Session("S");
		_env.Files.AppendMessage(node.FileName, Constants.SessionFile.RoleUser, "something to compact");
		_env.Files.AppendMessage(node.FileName, Constants.SessionFile.RoleAssistant, "an answer");
		var compaction = new SessionCompactionService(_env.Process, _env.Files, _env.Settings, _env.Registry, _env.Turns, queue: _env.Queue);

		var run = compaction.CompactAsync(node, new SessionCompactionOptionsModel(null, null, null, null));
		await Waits.Until(() => _env.Process.Launches.Count == 1);
		Assert.True(_env.Queue.IsCompacting(node.NodeId));

		_env.Process.Launches[0].Released.SetResult("compacted");
		await run.Within();
		Assert.False(_env.Queue.IsCompacting(node.NodeId));
	}

	[Fact]
	public async Task TheDaemonClientsStop_EndsQueuedTurnsToo_AndHolds()
	{
		var node = _env.Session("S");
		await _env.Block(node);
		var queued = _env.Run(node, "queued");
		await _env.WaitQueued(node, 1);
		using var client = new InProcDaemonClient(_env.Registry, _env.Turns, _env.Scheduler, _env.Files, new InProcFakeIndexService(),
			_env.Attention, _env.Tags.Service, new Lazy<ISessionStopService>(() => _env.Stop));

		Assert.True(await client.StopSessionAsync(node.NodeId));
		await queued.Within();
		await _env.Idle(node);

		Assert.Single(_env.Process.Launches);
		Assert.NotNull(node.HeldSinceUtc);
	}
}
