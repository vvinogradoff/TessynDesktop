using System;

namespace TessynDesktop.Models;

/// <summary>The pid and start time (UTC) that identify a live streaming process, as the turn journal records them (FR.36.2, FR.36.6).</summary>
/// <remarks>Created by Claude</remarks>
public sealed record StreamingProcessIdentity(int Pid, DateTime StartTimeUtc);
