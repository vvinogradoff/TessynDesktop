using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services.Turns;

/// <summary>
/// TC.RCV.24 (A11.Q6, FR.36.3): the SYSTEM line is the only notice a recovery pass gives. A pass over records of an earlier run (resumed, not resumed, and a
/// record whose session is gone) is run on <see cref="TurnRecoveryEnv"/> while the parts that could raise a notice are wired the way the daemon wires them:
/// <list type="bullet">
/// <item>the real <see cref="AttentionService"/> over a real ledger store and the env's file service, with spies on <c>AttentionChanged</c> and <c>ItemsCreated</c>
/// (a Focus item or an attention alert), and its ledgers read back;</item>
/// <item>the real <see cref="TelegramBridgeService"/> in its default AnswersOnly mode, subscribed to a fake daemon client that is fed by every line the pass appends (the
/// daemon's file tap), over a fake Telegram client; a control answer afterwards proves the wiring is live, and it must be the only message sent;</item>
/// <item>the real <see cref="RemoteEventBus"/> with a spy on every published event, and a fake toast service (<see cref="FakeNotificationService"/>).</item>
/// </list>
/// Limits, stated: the bus and the toast service have no feeder in this test (nothing in the recovery service or the fake turn service publishes to them), so for those
/// two the test is a spy that nothing reaches them from the parts it wires, not a drive of the daemon's real notification publishers. The resumed turns' own entries
/// come from the fake turn service, so they are out of scope; the entries counted are those the recovery service itself writes.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnRecoveryNoOtherNoticeTests : IDisposable
{
	private const string ControlAnswer = "control answer";

	private readonly TurnRecoveryEnv _e = new();
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "tessyn-rcv24-" + Guid.NewGuid().ToString("N"));
	private readonly FakeTelegramClientForBridge _telegram = new();
	private readonly FakeNotificationService _toasts = new();
	private readonly RemoteEventBus _bus = new();
	private readonly List<string> _busEvents = [];
	private readonly List<string> _attentionEvents = [];
	private readonly AttentionService _attention;
	private readonly FakeDaemonClientForTelegram _daemon;
	private readonly TelegramBridgeService _bridge;

	public TurnRecoveryNoOtherNoticeTests()
	{
		Directory.CreateDirectory(_dir);
		_attention = new AttentionService(new AttentionLedgerStore(Path.Combine(_dir, "attention")), _e.Files);
		_attention.AttentionChanged += (_, args) => { lock (_attentionEvents) _attentionEvents.Add("changed:" + args.NodeId); };
		_attention.ItemsCreated += (_, _) => { lock (_attentionEvents) _attentionEvents.Add("created"); };
		_bus.Published += n => { lock (_busEvents) _busEvents.Add(n.Method); };

		var settings = _e.Settings.Settings;
		settings.TelegramEnabled = true;
		settings.TelegramChatId = -1001;
		settings.TelegramAllowedUserIds = [555];
		Assert.Equal(TelegramMirrorMode.AnswersOnly, settings.TelegramMirrorMode);   // the default the bridge runs in

		_daemon = new FakeDaemonClientForTelegram(_e.Files);
		_bridge = new TelegramBridgeService(_e.Settings, _telegram, _daemon, new FakeDirectoryLabelServiceForTelegram(),
			new TelegramInbox(_telegram, Path.Combine(_dir, "inbox")));
		_e.Files.LineAppended += (file, role, content) => _daemon.RaiseEntryAppended(file, role, content);   // the file tap the daemon subscribes the mirror to
	}

	public void Dispose()
	{
		_bridge.Stop();
		_bridge.ReconciliationTask.Wait(TimeSpan.FromSeconds(5));
		_bus.Dispose();
		_e.Dispose();
		try { Directory.Delete(_dir, recursive: true); }
		catch (IOException) { }
		catch (UnauthorizedAccessException) { }
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task TC_RCV_24_APassWithResumedAndNotResumedRecordsRaisesOnlySystemLines(bool resumeOn)
	{
		_e.Settings.Settings.ResumeInterruptedTurns = resumeOn;
		foreach (var id in new[] { "young", "old" })
		{
			var node = _e.AddNode(id);
			_daemon.AddNode(node);
			_e.Settings.Settings.TelegramTopicThreadIdsByNodeId[id] = 42;
		}

		_e.Leave("t-young", "young", ago: TimeSpan.FromHours(1));
		_e.Leave("t-old", "old", ago: TimeSpan.FromHours(30));          // too old with the default maximum age
		_e.Leave("t-gone", "gone-session", ago: TimeSpan.FromHours(1));  // its session no longer exists: logged and removed, no line
		_bridge.Start();

		await _e.RunAsync();

		// Only SYSTEM lines were written, one for each record whose session exists.
		Assert.Equal(2, _e.Files.Appended.Count);
		Assert.All(_e.Files.Appended, line => Assert.Equal(Constants.SessionFile.RoleSystem, line.Role));
		Assert.All(_e.Files.Appended, line => Assert.StartsWith("[Interrupted] ", line.Text, StringComparison.Ordinal));
		Assert.Equal(resumeOn ? ["young"] : [], _e.Turns.Runs.Select(run => run.NodeId));

		// No Focus item, no attention alert: nothing was raised and every ledger is empty.
		lock (_attentionEvents)
			Assert.Empty(_attentionEvents);
		Assert.All(new[] { "young", "old", "gone-session" }, id => Assert.Empty(_attention.GetItems(id)));

		// No toast and no notification event.
		Assert.Empty(_toasts.Toasts);
		lock (_busEvents)
			Assert.Empty(_busEvents);

		// No Telegram message: a control answer, through the same tap, is the first and only message the bridge sends, so its wiring is live.
		_daemon.RaiseEntryAppended("young.txt", Constants.SessionFile.RoleAssistant, ControlAnswer);
		_daemon.RaiseTurnCompleted("young.txt");
		var until = DateTime.UtcNow.AddSeconds(15);
		while (DateTime.UtcNow < until && _telegram.SentMessages.Count == 0)
			await Task.Delay(50);

		var sent = Assert.Single(_telegram.SentMessages);
		Assert.Contains(ControlAnswer, sent.text, StringComparison.Ordinal);
	}
}
