using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.ViewModels;

/// <summary>
/// The queue strip (FR.12.40), the Stop button's offer and the notice after a Stop (FR.12.38). The daemon keeps the queue: the strip is read
/// with <c>session.queue.get</c> when a session opens and on every <c>session.queue.changed</c> of it, and never guessed here.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class SessionPaneViewModel
{
	private Task _queueTask = Task.CompletedTask;
	private bool _queueRunning;
	private bool _queuePending;
	private int _runningWorkers;
	private int _noticeToken;

	/// <summary>The queued messages of the open session, in run order.</summary>
	public ObservableCollection<QueueRowViewModel> QueuedRows { get; } = [];

	/// <summary>The items held after a Stop.</summary>
	public ObservableCollection<QueueRowViewModel> HeldRows { get; } = [];

	public bool HasQueue => QueuedRows.Count > 0 || HeldRows.Count > 0;

	public bool HasHeld => HeldRows.Count > 0;

	/// <summary>The notice of the last Stop, above the input box; null when there is none.</summary>
	[ObservableProperty]
	private string? _stopNotice;

	/// <summary>How long the Stop notice stays; tests shorten it.</summary>
	public TimeSpan StopNoticeDuration { get; set; } = Constants.QueueTexts.StopNoticeDuration;

	/// <summary>The live row's queued count was clicked: the view brings the strip into sight.</summary>
	public event EventHandler? QueueFocusRequested;

	/// <summary>Stop is offered while a turn runs or is queued, or a worker of the session runs (FR.12.38).</summary>
	private bool CanStop() =>
		HasSession && (IsRunning || _runningWorkers > 0 || QueuedRows.Count > 0
			|| (NodeId != null && _turnStates.TryGetValue(NodeId, out var state) && state.Turns.Count > 0));

	private void RaiseStopState()
	{
		OnPropertyChanged(nameof(ShowStopButton));
		OnPropertyChanged(nameof(ShowSendButton));
		StopCommand.NotifyCanExecuteChanged();
	}

	private void SetRunningWorkers(int count)
	{
		if (_runningWorkers == count)
			return;

		_runningWorkers = count;
		RaiseStopState();
	}

	/// <summary>A session opened or closed: the strip, the notice and the worker count of the previous one go.</summary>
	private void ResetQueue()
	{
		_runningWorkers = 0;
		QueuedRows.Clear();
		HeldRows.Clear();
		ClearStopNotice();
		RaiseQueueChanged();
	}

	private void RaiseQueueChanged()
	{
		OnPropertyChanged(nameof(HasQueue));
		OnPropertyChanged(nameof(HasHeld));
		RaiseStopState();
	}

	/// <summary>Reads the queue again; at most one read runs, and a change during it causes one more.</summary>
	private Task RequestQueue()
	{
		_queuePending = true;
		if (!_queueRunning)
		{
			_queueRunning = true;
			_queueTask = RunQueueLoopAsync();
		}

		return _queueTask;
	}

	private async Task RunQueueLoopAsync()
	{
		try
		{
			while (_queuePending)
			{
				_queuePending = false;
				var id = NodeId;
				if (id == null)
					continue;

				try
				{
					var queue = await _client.SessionQueueGetAsync(id);
					if (id == NodeId)
						ApplyQueue(queue);
					else
						_queuePending = true;   // another session opened meanwhile: read its queue
				}
				catch (Exception ex)
				{
					_logger.LogWarning(ex, "session.queue.get failed for {NodeId}", id);
				}
			}
		}
		finally
		{
			_queueRunning = false;
		}
	}

	private void ApplyQueue(SessionQueueResult queue)
	{
		var label = queue.SendNow == RemoteProtocol.SessionQueue.SendNowInject ? Constants.QueueTexts.SendNowInject : Constants.QueueTexts.SendNowInterrupt;
		QueuedRows.Clear();
		HeldRows.Clear();
		foreach (var item in queue.Items)
		{
			var row = new QueueRowViewModel(item, label);
			(row.IsHeld ? HeldRows : QueuedRows).Add(row);
		}

		_logger.LogInformation("Queue strip: {Queued} queued, {Held} held for {NodeId}", QueuedRows.Count, HeldRows.Count, queue.NodeId);
		RaiseQueueChanged();
	}

	[RelayCommand]
	private Task RemoveQueuedAsync(QueueRowViewModel row) =>
		QueueActionAsync(row, "remove", id => _client.SessionQueueRemoveAsync(id, row.Id));

	[RelayCommand]
	private Task SendNowQueuedAsync(QueueRowViewModel row) =>
		QueueActionAsync(row, "sendNow", id => _client.SessionQueueSendNowAsync(id, row.Id));

	[RelayCommand]
	private Task DeliverHeldAsync(QueueRowViewModel row) =>
		QueueActionAsync(row, "deliver", id => _client.SessionQueueDeliverAsync(id, row.Id));

	[RelayCommand]
	private Task DiscardHeldAsync(QueueRowViewModel row) =>
		QueueActionAsync(row, "discard", id => _client.SessionQueueDiscardAsync(id, row.Id));

	private async Task QueueActionAsync(QueueRowViewModel row, string action, Func<string, Task> call)
	{
		var id = NodeId;
		if (id == null)
			return;

		try
		{
			Error = null;
			await call(id);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "session.queue.{Action} failed for {NodeId}", action, id);
			if (id == NodeId)
				Error = Constants.QueueTexts.ActionFailed + ex.Message;
		}

		if (id == NodeId)
			await RequestQueue();   // the daemon also announces the change; this covers a lost event and a row that was already gone
	}

	// ---- the Stop notice ----

	/// <summary>The words of a Stop's result; the parts that are zero are left out.</summary>
	public static string StopNoticeText(SessionStopResult result)
	{
		var parts = new List<string>();
		Add(result.NotSent, Constants.QueueTexts.NotSentOne, Constants.QueueTexts.NotSentMany);
		Add(result.Held, Constants.QueueTexts.HeldOne, Constants.QueueTexts.HeldMany);
		Add(result.WorkersStopped, Constants.QueueTexts.WorkersOne, Constants.QueueTexts.WorkersMany);
		return parts.Count == 0 ? Constants.QueueTexts.Stopped : $"{Constants.QueueTexts.Stopped} {string.Join(", ", parts)}.";

		void Add(int count, string one, string many)
		{
			if (count > 0)
				parts.Add(count == 1 ? one : string.Format(CultureInfo.CurrentCulture, many, count));
		}
	}

	private void ShowStopNotice(SessionStopResult result)
	{
		var token = ++_noticeToken;
		StopNotice = StopNoticeText(result);
		if (StopNoticeDuration > TimeSpan.Zero && StopNoticeDuration != Timeout.InfiniteTimeSpan)
			_ = Task.Delay(StopNoticeDuration).ContinueWith(_ => _ui.Post(() =>
			{
				if (token == _noticeToken)
					StopNotice = null;
			}), TaskScheduler.Default);
	}

	private void ClearStopNotice()
	{
		_noticeToken++;
		StopNotice = null;
	}

	private void OnQueueClicked(object? sender, EventArgs e) => _ui.Post(() =>
	{
		if (HasQueue)
			QueueFocusRequested?.Invoke(this, EventArgs.Empty);
	});
}
