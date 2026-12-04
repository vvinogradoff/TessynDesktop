using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace TessynDesktop.Tests.Services.Turns;

/// <summary>
/// TC.RCV.12 (FR.36.3), the wiring half: recovery runs once, after the scheduler has started and the elevated-run reconcile has run. The host has no in-process test
/// harness, so the order is pinned in the source of <c>DaemonHost.Run</c> (a text check, stated as such), and the host log is checked by the daemon-level E2E
/// (<c>HostInterruptedTurnsE2ETests</c>: the scheduler's start line comes before the first recovery line). That recovery loads only records of other runs is
/// <c>TurnRecoveryServiceTests</c>.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnRecoveryStartOrderTests
{
	[Fact]
	public void TC_RCV_12_DaemonHostStartsTheSchedulerThenTheElevatedRunReconcileThenRecovery()
	{
		var source = File.ReadAllText(HostSource());
		var scheduler = source.IndexOf("GetRequiredService<ISchedulerService>().Start()", StringComparison.Ordinal);
		var reconcile = source.IndexOf("GetRequiredService<IElevatedRunService>().Start()", StringComparison.Ordinal);
		var recovery  = source.IndexOf("GetRequiredService<ITurnRecoveryService>().RunAsync(", StringComparison.Ordinal);

		Assert.True(scheduler >= 0 && reconcile >= 0 && recovery >= 0, "A start call of DaemonHost.Run was not found (renamed?)");
		Assert.True(scheduler < reconcile, "The elevated-run reconcile starts before the scheduler");
		Assert.True(reconcile < recovery, "Recovery starts before the elevated-run reconcile");
		Assert.Equal(recovery, source.LastIndexOf("GetRequiredService<ITurnRecoveryService>().RunAsync(", StringComparison.Ordinal));
	}

	private static string HostSource([CallerFilePath] string thisFile = "") =>
		Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "..", "TessynDesktop", "DaemonHost.cs"));
}
