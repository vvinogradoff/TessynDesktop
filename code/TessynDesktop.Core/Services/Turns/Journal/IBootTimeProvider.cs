using System;

namespace TessynDesktop.Services;

/// <summary>The PC's last boot time, to tell "the PC restarted" from a daemon-only stop (FR.36.3 step 3). Injectable for tests.</summary>
/// <remarks>Created by Claude</remarks>
public interface IBootTimeProvider
{
	/// <summary>When the PC last booted, UTC.</summary>
	DateTimeOffset LastBootUtc { get; }
}
