using System;
using Serilog;

namespace TessynDesktop.Services;

/// <summary>
/// FR.36.1: at the start of a Windows session end (WM_QUERYENDSESSION, the earliest sign, before the children of the daemon can die) the journal is marked
/// <c>stoppedBy: "restart"</c> and frozen, so their turns, ending through the normal error path, keep their records. If the shutdown is then cancelled the
/// freeze is lifted again; if it goes through, the journal stays frozen. Disposing unsubscribes.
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
		_signal.QueryEndSession     += OnQuery;
		_signal.EndSessionCancelled += OnCancelled;
		_signal.SessionEnded        += OnQuery;
	}

	private void OnQuery() => Run(_journal.FreezeForSessionEnd, "The Windows session is ending: the turn journal is frozen for the next start");

	private void OnCancelled() => Run(_journal.UnfreezeAfterCancelledSessionEnd, "The shutdown was cancelled: the turn journal is unfrozen");

	private static void Run(Action action, string message)
	{
		try
		{
			action();
			Log.Information(message);
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Could not change the freeze of the turn journal at the end of the Windows session");
		}
	}

	public void Dispose()
	{
		_signal.QueryEndSession     -= OnQuery;
		_signal.EndSessionCancelled -= OnCancelled;
		_signal.SessionEnded        -= OnQuery;
	}
}
