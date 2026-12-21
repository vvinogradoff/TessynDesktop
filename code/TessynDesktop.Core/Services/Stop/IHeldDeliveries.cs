using System.Collections.Generic;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>The deliveries and schedules a Stop holds (FR.12.39); implemented by the scheduler, which owns them.</summary>
/// <remarks>Created by Claude</remarks>
public interface IHeldDeliveries
{
	/// <summary>The due Mailbox Delivery and one-shot schedules of a session on hold; empty when it is not on hold.</summary>
	IReadOnlyList<ScheduleModel> GetHeld(string nodeId);

	/// <summary>Releases the hold and queues the held items, merged, as the session's next turn.</summary>
	bool DeliverHeld(string nodeId);

	/// <summary>Deletes a held item; nothing of it is delivered.</summary>
	bool Discard(string nodeId, string scheduleId);
}
