using System.Text.Json;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;

namespace TessynDesktop.Client;

/// <summary>Reads the <c>session.queue.changed</c> notification (FR.12.40) of <see cref="ITessynClient.NotificationReceived"/>; false when it is another method or does not fit.</summary>
public static class QueueNotificationExtensions
{
	public static bool TryGetSessionQueueChanged(this RemoteNotification notification, out SessionQueueChangedPayload payload)
	{
		payload = null!;
		if (notification.Method != RemoteProtocol.Events.SessionQueueChanged)
			return false;

		var parsed = notification.Params.Deserialize<SessionQueueChangedPayload>(TdcpJsonOptions.Default);
		if (parsed?.NodeId == null)
			return false;

		payload = parsed;
		return true;
	}
}
