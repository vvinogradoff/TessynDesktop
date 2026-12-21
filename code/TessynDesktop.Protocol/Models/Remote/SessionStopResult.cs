namespace TessynDesktop.Models.Remote;

/// <summary>Answer of session.stop and turn.stop (FR.12.38).</summary>
/// <param name="Stopped">A turn, a queued message, a process or a worker was stopped.</param>
/// <param name="NotSent">How many queued messages were cancelled.</param>
/// <param name="Held">How many deliveries and schedules are now held (FR.12.39).</param>
/// <param name="WorkersStopped">How many workers were stopped.</param>
/// <remarks>Created by Claude</remarks>
public sealed record SessionStopResult(bool Stopped, int NotSent = 0, int Held = 0, int WorkersStopped = 0);
