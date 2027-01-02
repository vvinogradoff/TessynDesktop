using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.Services;

/// <summary>Stop (FR.12.38, FR.15.25) and the actions of the queue strip (FR.12.40).</summary>
/// <remarks>Created by Claude</remarks>
public interface ISessionStopService
{
	/// <summary>Stops everything the session and its workers have in flight and puts them on hold.</summary>
	Task<SessionStopOutcome> StopAsync(string nodeId, StopOrigin origin);

	/// <summary>The queued rows in run order, then the held ones.</summary>
	SessionQueueResult GetQueue(string nodeId);

	/// <summary>Cancels one queued message; false when it is no longer queued.</summary>
	bool Remove(string nodeId, string itemId);

	/// <summary>Writes a queued message into the running turn, or stops that turn only and runs the message next.</summary>
	Task<string> SendNowAsync(string nodeId, string itemId);

	/// <summary>Writes a queued message into the running streaming turn; when that is not possible now it keeps its place, and the result is false.</summary>
	Task<bool> TryInjectAsync(string nodeId, string itemId);

	/// <summary>Releases the hold and delivers the held items; false when the item is not held.</summary>
	bool Deliver(string nodeId, string itemId);

	/// <summary>Deletes a held item.</summary>
	bool Discard(string nodeId, string itemId);
}
