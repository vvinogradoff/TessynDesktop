using System.Diagnostics.CodeAnalysis;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.Client;

/// <summary>Reads the <c>apiModels.changed</c> notification of <see cref="ITessynClient.NotificationReceived"/> (FR.34.5); false when it is another method or does not fit.</summary>
public static class ApiModelsNotificationExtensions
{
	/// <summary><c>apiModels.changed</c>: a key or a model changed (reload <c>ApiKeysListAsync</c> and <c>ApiModelsListAsync</c>).</summary>
	public static bool TryGetApiModelsChanged(this RemoteNotification notification, [NotNullWhen(true)] out ApiModelsChangedPayload? payload) =>
		notification.TryRead(RemoteProtocol.ApiModelsApi.ChangedEvent, out payload);
}
