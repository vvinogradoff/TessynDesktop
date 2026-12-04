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

	/// <param name="stopProcesses">What stops the engines' processes (<c>ISessionEngineRouter.TerminateAll</c>).</param>
	public OrderlyStop(ITurnJournal journal, Action stopProcesses)
	{
		_journal       = journal;
		_stopProcesses = stopProcesses;
	}

	/// <summary>Marks the journal, then stops the processes.</summary>
	public void Run()
	{
		_journal.MarkAllStoppedByRestart();
		_stopProcesses();
	}
}
