using Microsoft.Extensions.Logging;
using TessynDesktop.Client;

namespace TessynDesktop.WPF.Services;

/// <summary>
/// Tells the daemon whether this desktop shows its screensaver (<c>client.setPresence</c>), so the phone is pushed only while the user is away. It reports once on
/// attach (the connect), again every time the client reconnects (the daemon forgets a report when the client's stream closes, and a restarted daemon never had it)
/// and whenever the screensaver goes up or down; a change of the slideshow image is not a change. Every report carries the state read at the moment it is
/// sent and reports are sent one after the other, so the last word the daemon hears is always the current state. A daemon without the method, or a failed call,
/// only costs a log line: the phone then keeps getting pushes, which is the safe side.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class DesktopPresenceService : IDisposable
{
	private readonly ITessynClient _client;
	private readonly ScreensaverController _screensaver;
	private readonly ILogger<DesktopPresenceService> _logger;
	private readonly object _lock = new();
	private Task _pending = Task.CompletedTask;
	private bool _attached;
	private bool _lastReported;

	public DesktopPresenceService(ITessynClient client, ScreensaverController screensaver, ILogger<DesktopPresenceService> logger)
	{
		_client = client;
		_screensaver = screensaver;
		_logger = logger;
	}

	/// <summary>Completes when no report is on its way (tests).</summary>
	public Task WhenIdleAsync()
	{
		lock (_lock)
			return _pending;
	}

	/// <summary>Starts following the screensaver and the connection, and reports the current state.</summary>
	public void Attach()
	{
		if (_attached)
			return;

		_attached = true;
		_lastReported = _screensaver.IsActive;
		_screensaver.Changed += OnScreensaverChanged;
		_client.StateChanged += OnClientStateChanged;
		Report();
	}

	private void OnScreensaverChanged(object? sender, EventArgs e)
	{
		// The slideshow raises Changed for every image; only the cover going up or down is news.
		bool changed;
		lock (_lock)
		{
			changed = _screensaver.IsActive != _lastReported;
			_lastReported = _screensaver.IsActive;
		}

		if (changed)
			Report();
	}

	private void OnClientStateChanged(object? sender, TessynClientStateChangedEventArgs e)
	{
		if (e.Current == TessynClientState.Connected)
			Report();
	}

	private void Report()
	{
		lock (_lock)
			_pending = _pending.ContinueWith(_ => SendAsync(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
	}

	private async Task SendAsync()
	{
		var away = _screensaver.IsActive;
		try
		{
			await _client.ClientSetPresenceAsync(away).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			_logger.LogInformation(ex, "The presence report (away: {Away}) could not be sent", away);
		}
	}

	public void Dispose()
	{
		if (!_attached)
			return;

		_attached = false;
		_screensaver.Changed -= OnScreensaverChanged;
		_client.StateChanged -= OnClientStateChanged;
	}
}
