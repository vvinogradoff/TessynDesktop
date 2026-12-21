using System.Globalization;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.ViewModels;

/// <summary>One row of the queue strip (FR.12.40): a queued message or a held item.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class QueueRowViewModel
{
	public QueueRowViewModel(SessionQueueItemDto item, string sendNowLabel)
	{
		Id = item.Id;
		IsHeld = item.State == RemoteProtocol.SessionQueue.StateHeld;
		Source = item.Source;
		FirstLine = item.FirstLine;
		var local = item.QueuedAtUtc.ToLocalTime();
		TimeText = local.ToString(local.Date == DateTime.Today ? "HH:mm" : "yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
		SendNowLabel = sendNowLabel;
	}

	public string Id { get; }

	public bool IsHeld { get; }

	public string Source { get; }

	public string FirstLine { get; }

	public string TimeText { get; }

	/// <summary>What Send now does, as the button says it.</summary>
	public string SendNowLabel { get; }
}
