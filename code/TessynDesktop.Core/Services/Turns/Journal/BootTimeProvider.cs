using System;
using System.Diagnostics;

namespace TessynDesktop.Services;

/// <summary>Default <see cref="IBootTimeProvider"/>: the start time of the Windows System process, else the tick count taken from now.</summary>
/// <remarks>Stateless. Created by Claude.</remarks>
public sealed class BootTimeProvider : IBootTimeProvider
{
	/// <inheritdoc />
	public DateTimeOffset LastBootUtc
	{
		get
		{
			try
			{
				using var system = Process.GetProcessById(Constants.TurnRecovery.SystemProcessId);
				return new DateTimeOffset(system.StartTime.ToUniversalTime(), TimeSpan.Zero);
			}
			catch (Exception)
			{
				return DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
			}
		}
	}
}
