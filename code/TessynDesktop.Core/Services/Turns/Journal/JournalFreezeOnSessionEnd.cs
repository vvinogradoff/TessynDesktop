using System;
using Serilog;

namespace TessynDesktop.Services;

/// <summary>
/// FR.36.1: when the Windows session really ends, the journal is marked <c>stoppedBy: "restart"</c> and frozen, because the children of the daemon may die
/// before it does, and their turns would then end through the normal error path and delete their records. Not done on "session ending" (a cancelled
/// shutdown would leave the journal frozen while the daemon runs on). Disposing unsubscribes.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class JournalFreezeOnSessionEnd : IDisposable
{
	private static readonly ILogger Log = Serilog.Log.ForContext<JournalFreezeOnSessionEnd>();

	private readonly ISessionEndSignal _signal;
	private readonly ITurnJournal _journal;

	public JournalFreezeOnSessionEnd(ISessionEndSignal signal, ITurnJournal journal)
	{
		_signal  = signal;
		_journal = journal;
		_signal.SessionEnded += OnSessionEnded;
	}

	private void OnSessionEnded()
	{
		try
		{
			_journal.MarkAllStoppedByRestart();
			Log.Information("The Windows session ended: the turn journal is frozen for the next start");
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Could not freeze the turn journal at the end of the Windows session");
		}
	}

	public void Dispose() => _signal.SessionEnded -= OnSessionEnded;
}
