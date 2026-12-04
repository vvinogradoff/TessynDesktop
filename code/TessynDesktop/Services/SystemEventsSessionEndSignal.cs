using System;
using Microsoft.Win32;
using TessynDesktop.Services;

namespace TessynDesktop.Services;

/// <summary><see cref="ISessionEndSignal"/> over <c>SystemEvents.SessionEnded</c> (reason: logoff or shutdown). SystemEvents holds static handlers, so it unsubscribes on dispose.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class SystemEventsSessionEndSignal : ISessionEndSignal, IDisposable
{
	public event Action? SessionEnded;

	public SystemEventsSessionEndSignal() => SystemEvents.SessionEnded += OnSessionEnded;

	private void OnSessionEnded(object sender, SessionEndedEventArgs e) => SessionEnded?.Invoke();

	public void Dispose() => SystemEvents.SessionEnded -= OnSessionEnded;
}
