using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TessynDesktop.Client;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Services;

/// <summary>Starts the <see cref="DesktopPresenceService"/> for the client once the connection delivers it.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class DesktopPresenceHost : IHostedService, IDisposable
{
	private readonly ConnectionViewModel _connection;
	private readonly ScreensaverController _screensaver;
	private readonly ILoggerFactory _loggers;
	private DesktopPresenceService? _service;

	public DesktopPresenceHost(ConnectionViewModel connection, ScreensaverController screensaver, ILoggerFactory loggers)
	{
		_connection = connection;
		_screensaver = screensaver;
		_loggers = loggers;
	}

	public Task StartAsync(CancellationToken cancellationToken)
	{
		_connection.ClientReady += OnClientReady;
		if (_connection.Client is { } client)
			OnClientReady(client);

		return Task.CompletedTask;
	}

	public Task StopAsync(CancellationToken cancellationToken)
	{
		Dispose();
		return Task.CompletedTask;
	}

	private void OnClientReady(ITessynClient client)
	{
		_service?.Dispose();
		_service = new DesktopPresenceService(client, _screensaver, _loggers.CreateLogger<DesktopPresenceService>());
		_service.Attach();
	}

	public void Dispose()
	{
		_connection.ClientReady -= OnClientReady;
		_service?.Dispose();
		_service = null;
	}
}
