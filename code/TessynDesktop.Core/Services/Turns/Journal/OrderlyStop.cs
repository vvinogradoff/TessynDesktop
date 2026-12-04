using System;

namespace TessynDesktop.Services;

/// <summary>
/// The orderly stop of the daemon (exit, Restart daemon, a self-update; FR.36.1, TC.RCV.07): the journal is marked <c>stoppedBy: "restart"</c> and frozen
/// <b>before</b> the processes are stopped, because stopping them ends the running turns through their normal paths, and those must not delete their records.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class OrderlyStop
{
	private readonly ITurnJournal _journal;
	private readonly Action _stopProcesses;
	private readonly System.Threading.CancellationTokenSource? _recovery;

	/// <param name="stopProcesses">What stops the engines' processes (<c>ISessionEngineRouter.TerminateAll</c>).</param>
	/// <param name="recovery">The recovery pass's token source: cancelled first, so no new resume starts once the stop begins (the records not yet handled stay for the next start).</param>
	public OrderlyStop(ITurnJournal journal, Action stopProcesses, System.Threading.CancellationTokenSource? recovery = null)
	{
		_journal       = journal;
		_stopProcesses = stopProcesses;
		_recovery      = recovery;
	}

	/// <summary>Stops the recovery pass, marks the journal, then stops the processes.</summary>
	public void Run()
	{
		try
		{
			_recovery?.Cancel();
		}
		catch (ObjectDisposedException)
		{
		}
		_journal.MarkAllStoppedByRestart();
		_stopProcesses();
	}
}
