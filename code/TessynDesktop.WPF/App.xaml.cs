using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.State;
using TessynDesktop.WPF.Switch;
using TessynDesktop.WPF.ViewModels;
using TessynDesktop.WPF.Views;
using TessynDesktop.WPF.Views;

namespace TessynDesktop.WPF;

/// <summary>Application entry: single-instance mutex, Generic Host with DI, Serilog and global exception logging.</summary>
/// <remarks>Created by Claude</remarks>
public partial class App : Application
{
	private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(6);

	private IHost? _host;
	private SingleInstanceGuard? _singleInstance;
	private bool _activationPending;

	/// <summary>The application's service provider (set once the host is built).</summary>
	public IServiceProvider Services => _host!.Services;

	protected override async void OnStartup(StartupEventArgs e)
	{
		base.OnStartup(e);

		var startup = System.Diagnostics.Stopwatch.StartNew();
		var options = StartupOptions.Parse(e.Args);
		if (options.TestWindow)
		{
			TestWindowFocusGuard.CaptureForegroundAtStart();
			// Test windows are created and destroyed rapidly; keep them off the GPU (a bugcheck in the AMD display driver hit during a full E2E run).
			System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
		}

		_singleInstance = new SingleInstanceGuard(options.MutexName);
		if (!_singleInstance.TryAcquire())
		{
			// The running instance has been asked to come to the front.
			_singleInstance = null;
			Shutdown();
			return;
		}

		_singleInstance.ListenForActivation(() => Dispatcher.BeginInvoke(new Action(() => ActivateMainWindow(options))));

		var paths = options.DataRoot == null ? new AppPaths() : new AppPaths(options.DataRoot);
		Log.Logger = new LoggingSetup().CreateLogger(paths);

		// FR.35: no WebView2 runtime means nothing can be shown; explain it with the download link instead of crashing.
		if (!new WebViewRuntimeCheck().IsInstalled())
		{
			ShowMissingWebViewRuntime();
			Shutdown();
			return;
		}

		// A23 Q7: a newer build under SourceCodesLocation is copied over this run folder by a script that waits for this process to exit and starts the client again.
		if (options.SelfUpdateEnabled && UpdateBeforeStart(options, paths))
		{
			Shutdown();
			return;
		}

		_host = Host.CreateDefaultBuilder()
			.UseSerilog(Log.Logger)
			.ConfigureServices(services => new ServiceRegistration().Register(services, paths, Dispatcher, options))
			.Build();

		var logger = _host.Services.GetRequiredService<ILogger<App>>();
		var hostBuilt = startup.ElapsedMilliseconds;
		_host.Services.GetRequiredService<GlobalExceptionLogger>().Attach(this);
		logger.LogInformation("TessynDesktop.WPF starting");
		_host.Services.GetRequiredService<PreviewFileStore>().Clean(); // files of earlier previews

		// The WebView2 environment takes a second or more to create; start it now so it overlaps with the rest of the startup.
		_ = _host.Services.GetRequiredService<WebViewEnvironmentProvider>().GetAsync();

		await _host.StartAsync();
		await _host.Services.GetRequiredService<IClientStateStore>().LoadAsync();
		var stateLoaded = startup.ElapsedMilliseconds;

		_host.Services.GetRequiredService<ShellModuleLoader>().Load();
		_host.Services.GetRequiredService<AppearanceApplier>().Start();   // the stored theme and fonts, before any window exists
		_host.Services.GetRequiredService<ListDisplayService>().Start();    // the date format of the session rows
		_host.Services.GetRequiredService<ColourApplier>().Start();       // the colour palette (Settings, Colours), likewise
		var window = _host.Services.GetRequiredService<MainWindow>();
		var windowCreated = startup.ElapsedMilliseconds;
		MainWindow = window;
		var appearanceApplier = _host.Services.GetRequiredService<AppearanceApplier>();
		appearanceApplier.ApplyToWindow(window);   // FR.9.14: the window is styled for the stored theme before it is shown ...
		window.ContentRendered += (_, _) => appearanceApplier.ApplyToWindow(window);   // ... and again once its first frame is up
		window.Show();
		if (!options.TestWindow)
		{
			// FR.6.26: a test window is never active, so the guard would never arm there; it is not started at all.
			var focusGuard = _host.Services.GetRequiredService<FocusGuardController>();
			_host.Services.GetRequiredService<FocusGuardWpfBinder>().Attach(focusGuard, window);
			focusGuard.Start();
		}

		var liveUpdate = _host.Services.GetService<ILiveUpdate>();
		if (liveUpdate != null)
			liveUpdate.Checked += _host.Services.GetRequiredService<ConnectionViewModel>().RecheckDaemonBuild; // FR.32.9: the stale-daemon banner follows each check for a newer build
		liveUpdate?.Start(); // the once-a-minute check for a newer build (real environment only)
		if (_activationPending)
			ActivateMainWindow(options); // a second start arrived while this one was still starting
		logger.LogInformation("Startup: host built {Host} ms, state loaded {State} ms, window created {Created} ms, shown {Shown} ms",
			hostBuilt, stateLoaded, windowCreated, startup.ElapsedMilliseconds);
	}

	private static void ShowMissingWebViewRuntime()
	{
		Log.Warning("WebView2 runtime not found; showing the download message");
		var answer = MessageBox.Show(Constants.WebViewRuntime.MissingMessage, Constants.WebViewRuntime.MissingTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning);
		if (answer != MessageBoxResult.Yes)
			return;

		try
		{
			System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Constants.WebViewRuntime.DownloadUrl) { UseShellExecute = true });
		}
		catch (Exception ex)
		{
			Log.Warning(ex, "Could not open the WebView2 download page");
		}
	}

	/// <summary>True when an update was scheduled and this process must exit now (the script restarts it).</summary>
	private static bool UpdateBeforeStart(StartupOptions options, AppPaths paths)
	{
		using var loggers = new Serilog.Extensions.Logging.SerilogLoggerFactory(Log.Logger);
		var sourceLocation = new SourceBuilds(Path.Combine(paths.DataRoot, Constants.Switch.AppSettingsFileName)).ReadSourceLocation();
		var updater = new WpfSelfUpdater(AppContext.BaseDirectory, sourceLocation, new PowerShellScriptLauncher(), Path.GetTempPath(), loggers.CreateLogger<WpfSelfUpdater>());
		return updater.CheckAndScheduleRestart(Environment.ProcessId, options.Arguments) == SelfUpdateOutcome.RestartScheduled;
	}

	protected override void OnExit(ExitEventArgs e)
	{
		if (_host != null)
		{
			// A dialog still waiting for an answer would hold its caller forever.
			_host.Services.GetService<IDialogService>()?.CancelPending();

			// A newer build made while this client ran is copied by a script that waits for this process to end and starts nothing (the user is closing).
			_host.Services.GetService<ILiveUpdate>()?.OnExit();

			// Never block the UI thread on work that may need it: run the shutdown on the thread pool with a bounded wait.
			var host = _host;
			var session = host.Services.GetService<MainViewModel>()?.Session;
			var shutdown = Task.Run(async () =>
			{
				try
				{
					// Text typed in the last moments is still waiting for its debounced write: it goes to the daemon before the client is closed.
					if (session != null)
						await session.FlushDraftsAsync();

					await host.Services.GetRequiredService<IClientStateStore>().FlushAsync();
					await host.Services.GetRequiredService<ConnectionViewModel>().DisposeAsync();
					await host.StopAsync(TimeSpan.FromSeconds(3));
				}
				catch (Exception ex)
				{
					Log.Error(ex, "Shutdown failed");
				}
			});
			shutdown.Wait(ShutdownTimeout);
			host.Dispose();
		}

		Log.CloseAndFlush();
		_singleInstance?.Dispose();
		base.OnExit(e);
	}

	/// <summary>
	/// A second start asked for this instance: show, restore and raise the window. A test window must never take focus, so it ignores the request.
	/// A request that comes before the window exists is remembered and applied once it is shown.
	/// </summary>
	private void ActivateMainWindow(StartupOptions options)
	{
		if (options.TestWindow)
			return;

		if (MainWindow is not { IsLoaded: true } window)
		{
			_activationPending = true;
			return;
		}

		_activationPending = false;
		if (window.Visibility != Visibility.Visible)
			window.Show();

		if (window.WindowState == WindowState.Minimized)
			window.WindowState = WindowState.Normal;

		// Activate alone often only flashes the taskbar button; toggling Topmost reliably raises the window.
		window.Activate();
		window.Topmost = true;
		window.Topmost = false;
		window.Focus();
	}
}
