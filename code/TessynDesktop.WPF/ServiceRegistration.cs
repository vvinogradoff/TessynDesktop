using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TessynDesktop.Client;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.Rendering;
using TessynDesktop.WPF.State;
using TessynDesktop.WPF.Switch;
using TessynDesktop.WPF.Transcript;
using TessynDesktop.WPF.ViewModels;
using TessynDesktop.WPF.ViewModels.Settings;
using TessynDesktop.WPF.Views;

namespace TessynDesktop.WPF;

/// <summary>The DI composition root.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ServiceRegistration
{
	public void Register(IServiceCollection services, AppPaths paths, Dispatcher dispatcher, StartupOptions options)
	{
		services.AddSingleton(paths);
		services.AddSingleton(options);
		services.AddSingleton<IUiDispatcher>(new WpfUiDispatcher(dispatcher));
		services.AddTransient<GlobalExceptionLogger>();

		// Daemon connection: daemon.json discovery (overridable with --daemon-file) and the real TessynClient.
		services.AddSingleton<IDaemonLocator>(new DaemonLocator(options.DaemonFile));
		services.AddSingleton<ITessynClientFactory, TessynClientFactory>();
		services.AddSingleton<IDaemonHostLauncher>(sp => CreateHostLauncher(sp, paths, options));
		services.AddSingleton<DaemonRestarter>(sp => CreateRestarter(sp, paths, options));
		services.AddSingleton<UpdateNoticeViewModel>();
		// FR.35: the update source is chosen once, at start: the source tree when SourceCodesLocation holds a WPF build, otherwise GitHub releases; never both.
		var updateSource = options.IsRealEnvironment && !SourceBuilds.IsBuildOutput(AppContext.BaseDirectory)
			? UpdateSourceSelector.Select(new SourceBuilds(Path.Combine(paths.DataRoot, Constants.Switch.AppSettingsFileName)).ReadSourceLocation())
			: (UpdateSource?)null;
		if (updateSource != null)
			services.AddSingleton<ILiveUpdate>(sp => CreateLiveUpdate(sp, paths, options, updateSource.Value));
		var releaseVersion = updateSource == UpdateSource.GitHubReleases ? AppVersion.Read() : null;
		services.AddSingleton<ConnectionViewModel>(sp => new ConnectionViewModel(
			sp.GetRequiredService<IDaemonLocator>(), sp.GetRequiredService<ITessynClientFactory>(), sp.GetRequiredService<IUiDispatcher>(),
			sp.GetRequiredService<ILogger<ConnectionViewModel>>(), sp.GetRequiredService<IDaemonHostLauncher>(),
			RestarterFor(sp.GetRequiredService<IDaemonHostLauncher>(), () => sp.GetRequiredService<DaemonRestarter>()),
			sp.GetRequiredService<IClientSettingsStore>(), releaseClientVersion: releaseVersion));

		services.AddSingleton<TreeContext>();
		services.AddSingleton<IShellModule, TreeShellModule>();
		if (options.TestWindow)
		{
			services.AddSingleton<IFolderPicker>(sp => new ScriptedFolderPicker(options.TestFolderAnswers, sp.GetRequiredService<ILogger<ScriptedFolderPicker>>()));
			services.AddSingleton<IFilePicker, ScriptedFilePicker>();
		}
		else
		{
			services.AddSingleton<IFolderPicker, WpfFolderPicker>();
			services.AddSingleton<IFilePicker, WpfFilePicker>();
		}

		services.AddSingleton<Func<ITessynClient, TreeViewModel>>(sp => client =>
		{
			var tree = new TreeViewModel(
				client, sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<ILogger<TreeViewModel>>(), Constants.Timeouts.SearchDebounce,
				new TreeOperations(client, sp.GetRequiredService<IDialogService>(), sp.GetRequiredService<IFolderPicker>(), sp.GetRequiredService<ILogger<TreeOperations>>()),
				new TreeNodeInfoLoader(client, sp.GetRequiredService<ILogger<TreeNodeInfoLoader>>()));
			sp.GetRequiredService<TreeContext>().Current = tree;
			return tree;
		});
		services.AddSingleton<UrlPolicy>();
		services.AddSingleton<BrowserAddressInput>();
		// The concrete system launcher stays resolvable: the browser bar's "Open in system browser" must never route back into a preview window.
		// IUrlLauncher is the routing decorator (FR.29.4): one per app, over the one router; the router itself does not depend on IUrlLauncher, so there is no cycle.
		// A test window never starts a browser: the launcher only logs the address.
		// FR.6.26: one Focus guard per app (one hook thread, one foreground lock); App starts it after the main window exists, never under --test-window.
		services.AddSingleton<IFocusGuardNative, Win32FocusGuardNative>();
		services.AddSingleton(_ => new FocusGuardPolicy(TimeProvider.System));
		services.AddSingleton(_ => new FocusGuardWpfBinder(dispatcher));
		services.AddSingleton<IFocusGuardUi>(sp => sp.GetRequiredService<FocusGuardWpfBinder>());
		services.AddSingleton(sp => new FocusGuardController(sp.GetRequiredService<IFocusGuardNative>(), sp.GetRequiredService<FocusGuardPolicy>(), sp.GetRequiredService<IClientSettingsStore>(),
			sp.GetRequiredService<IFocusGuardUi>(), sp.GetRequiredService<ILogger<FocusGuardController>>(), TimeProvider.System));
		services.AddSingleton<IFocusGuardIntent>(sp => sp.GetRequiredService<FocusGuardController>());
		services.AddSingleton(sp => new SystemUrlLauncher(sp.GetRequiredService<UrlPolicy>(), sp.GetRequiredService<ILogger<SystemUrlLauncher>>(), options.TestWindow, sp.GetRequiredService<IFocusGuardIntent>()));
		// FR.26.9: the forced opens (Ctrl+click, "Open in system browser", the chips' "Open in browser") use this one, never the routing decorator.
		services.AddSingleton<ISystemUrlLauncher>(sp => sp.GetRequiredService<SystemUrlLauncher>());
		services.AddSingleton<IUrlLauncher>(sp => new PreviewRoutingUrlLauncher(sp.GetRequiredService<IPreviewRouter>(), sp.GetRequiredService<SystemUrlLauncher>(), sp.GetRequiredService<UrlPolicy>()));
		RegisterPreviewWindows(services, options);
		services.AddSingleton<IClipboardWriter, SystemClipboardWriter>();
		// FR.32.16: the real launcher goes through the Windows administrator prompt. Only a test window with --elevated-launcher=fake:<mode> gets the fake one (options.TestElevatedLauncher is null otherwise).
		if (options.TestElevatedLauncher is { } fakeMode)
			services.AddSingleton<IElevatedRunLauncher>(sp => new FakeElevatedRunLauncher(fakeMode, sp.GetRequiredService<ILogger<FakeElevatedRunLauncher>>()));
		else
			services.AddSingleton<IElevatedRunLauncher, ShellExecuteElevatedRunLauncher>();
		services.AddSingleton<MediaPreviewPolicy>();
		services.AddSingleton<PrivateAddressCheck>();
		services.AddSingleton<MediaProxyUrl>();
		services.AddSingleton<WebRequestPolicy>();
		services.AddTransient<FramePolicy>();   // one per preview surface: it counts that surface's expected frame load
		services.AddSingleton<RemoteMediaHttpClientFactory>();
		services.AddSingleton<RemoteMediaFetcher>(sp => new RemoteMediaFetcher(
			sp.GetRequiredService<RemoteMediaHttpClientFactory>().Create(), sp.GetRequiredService<MediaPreviewPolicy>(), sp.GetRequiredService<PrivateAddressCheck>()));
		services.AddSingleton<TranscriptMediaBroker>();
		services.AddSingleton<MediaLinkDetector>();
		services.AddSingleton<LocalPathDetector>();
		services.AddSingleton<ExternalOpenPolicy>();
		services.AddSingleton<FileKindClassifier>();
		services.AddSingleton<PreviewFileStore>();
		services.AddSingleton<IVideoThumbnailService, ShellVideoThumbnailService>();
		// A test window never starts a media player or any other program: the launcher only logs the file it was asked to open.
		if (options.TestWindow)
		{
			services.AddSingleton<IExternalFileLauncher, LoggingExternalFileLauncher>();
			services.AddSingleton<IShellStarter, LoggingShellStarter>();   // the original-file launcher keeps all its checks and only logs the launch (FR.26.10)
		}
		else
		{
			services.AddSingleton<IExternalFileLauncher, SystemExternalFileLauncher>();
			services.AddSingleton<IShellStarter, SystemShellStarter>();
		}

		services.AddSingleton<IOriginalFileLauncher, SystemOriginalFileLauncher>();
		services.AddSingleton<IEntryRenderer, MarkdigEntryRenderer>();
		services.AddSingleton<IMarkdownRenderer>(sp => (MarkdigEntryRenderer)sp.GetRequiredService<IEntryRenderer>());
		services.AddSingleton<SwitchLatencyTracker>();
		services.AddSingleton<WebViewEnvironmentProvider>();
		services.AddSingleton<ITranscriptSurface, WebView2TranscriptSurface>();
		services.AddSingleton<WebView2TranscriptSurface>(sp => (WebView2TranscriptSurface)sp.GetRequiredService<ITranscriptSurface>());
		services.AddSingleton<FilePreviewSurface>();
		services.AddSingleton<IPreviewSurface>(sp => sp.GetRequiredService<FilePreviewSurface>());
		services.AddSingleton<Func<ITessynClient, SessionPaneViewModel>>(sp => client => new SessionPaneViewModel(
			client, sp.GetRequiredService<ITranscriptSurface>(), sp.GetRequiredService<IEntryRenderer>(), sp.GetRequiredService<IUrlLauncher>(),
			sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<SwitchLatencyTracker>(), sp.GetRequiredService<ILogger<SessionPaneViewModel>>(),
			Constants.Limits.MaxCachedTranscripts,
			new FocusViewModel(client, sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<ILogger<FocusViewModel>>(),
				sp.GetRequiredService<IElevatedRunLauncher>(), sp.GetRequiredService<IClipboardWriter>()),
			new FilePreviewViewModel(
				new FilePreviewLoader(client, sp.GetRequiredService<FileKindClassifier>(), sp.GetRequiredService<PreviewFileStore>(), sp.GetRequiredService<ExternalOpenPolicy>(), sp.GetRequiredService<ITiffConverter>()),
				sp.GetRequiredService<IPreviewSurface>(), sp.GetRequiredService<IMarkdownRenderer>(), sp.GetRequiredService<IExternalFileLauncher>(),
				sp.GetRequiredService<ExternalOpenPolicy>(), sp.GetRequiredService<PreviewFileStore>(), sp.GetRequiredService<IUrlLauncher>(),
				sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<ILogger<FilePreviewViewModel>>(), sp.GetRequiredService<IVideoThumbnailService>(),
				original: sp.GetRequiredService<IOriginalFileLauncher>()),
			sp.GetRequiredService<MediaPreviewPolicy>(),
			sp.GetRequiredService<IClientStateStore>(),
			sp.GetRequiredService<ISystemUrlLauncher>(),
			sp.GetRequiredService<IOriginalFileLauncher>())
		{
			TestDropPaths = options.TestDropPaths,
			PreviewRouter = sp.GetRequiredService<IPreviewRouter>(),
			ShellLayout = sp.GetRequiredService<IShellLayout>(),   // FR.6.16: the Focus button brings the Focus panel forward
			Hints = sp.GetRequiredService<ShellButtonHints>(),   // FR.6.23.8: the buttons' tooltips name the keys in effect
			Dialogs = sp.GetRequiredService<IDialogService>(),
		});
		services.AddSingleton<IClientStateStore, JsonClientStateStore>();

		// Shell foundations (W0). Singletons by nature: each is the one registry or store of its kind for the whole window.
		services.AddSingleton<IClientSettingsStore, ClientSettingsStore>();
		services.AddSingleton<IShellSlots, ShellSlots>();
		services.AddSingleton<IShellCommands, ShellCommands>();
		services.AddSingleton(sp => new ShellButtonHints(sp.GetRequiredService<IShellCommands>(), sp.GetRequiredService<IClientSettingsStore>()));
		services.AddSingleton<ShellModuleLoader>();
		// A test window never opens a modal dialog: nobody could click it.
		if (options.TestWindow)
			services.AddSingleton<IDialogPresenter>(sp => new ScriptedDialogPresenter(options.TestDialogAnswers, sp.GetRequiredService<ILogger<ScriptedDialogPresenter>>()));
		else
			services.AddSingleton<IDialogPresenter, WpfDialogPresenter>();

		services.AddSingleton<IDialogService, DialogService>();
		services.AddSingleton<SessionListsHost>();
		services.AddSingleton<IShellModule, SessionListsModule>();
		services.AddSingleton<IShellModule, TurnLoopShellModule>();
		services.AddSingleton<IShellModule, ToolbarShellModule>();
		services.AddSingleton<ProfileViewModel>();
		services.AddSingleton<ProfileSwitchViewModel>();
		services.AddSingleton<ProfileHost>();
		services.AddSingleton<IShellModule, ProfileShellModule>();
		services.AddSingleton<IShellModule, ComposerShellModule>();
		services.AddSingleton<IShellModule, ScheduleShellModule>();

		// W7: the import picker (and global search).
		services.AddSingleton<ImportPickerHost>();
		services.AddSingleton<IShellModule, ImportShellModule>();

		// W6: the Settings window. The editor window of an MCP server is shown by its own presenter, a test window has no folder dialog to click either.
		services.AddSingleton<IMcpServerEditorPresenter, WpfMcpServerEditorPresenter>();
		services.AddSingleton<Func<ITessynClient, SettingsViewModel>>(sp => client => new SettingsViewModel(
			client, sp.GetRequiredService<IClientSettingsStore>(), sp.GetRequiredService<IShellCommands>(), sp.GetRequiredService<IDialogService>(),
			sp.GetRequiredService<IFolderPicker>(), sp.GetRequiredService<IMcpServerEditorPresenter>(), sp.GetRequiredService<ProfileViewModel>(),
			sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<ILoggerFactory>(), sp.GetRequiredService<IAppearanceService>(),
			sp.GetRequiredService<IPreviewSettingsService>(), sp.GetRequiredService<PreviewGroupMatcher>(), sp.GetRequiredService<IBrowserDataCleaner>(),
			sp.GetRequiredService<ConnectionViewModel>(), sp.GetRequiredService<IFilePicker>(), sp.GetRequiredService<ISystemUrlLauncher>()));
		services.AddSingleton<SettingsHost>();
		services.AddSingleton<IShellModule, SettingsShellModule>();

		// W10a: theme and fonts, the custom title bar, the status bar items, the screensaver.
		services.AddSingleton<ISystemThemeProbe, RegistrySystemThemeProbe>();
		services.AddSingleton<IAppearanceService, AppearanceService>();
		services.AddSingleton<AppearanceApplier>();
		services.AddSingleton<ColourApplier>();
		services.AddSingleton<ListDisplayService>();
		services.AddSingleton<IScreensaverImages, FolderScreensaverImages>();
		services.AddSingleton(sp => new ScreensaverController(sp.GetRequiredService<IClientSettingsStore>(), sp.GetRequiredService<IScreensaverImages>(), DateTime.UtcNow));
		services.AddSingleton(sp => new TitleBarViewModel(sp.GetRequiredService<IAppearanceService>(), sp.GetRequiredService<IClientSettingsStore>(), sp.GetRequiredService<IShellCommands>(),
			sp.GetRequiredService<IShellLayout>(), sp.GetRequiredService<IUiDispatcher>(), BuildNumber.Read(typeof(App).Assembly), SourceBuilds.IsBuildOutput(AppContext.BaseDirectory), sp.GetRequiredService<IPreviewRouter>()));
		services.AddSingleton<StatusBarViewModel>();

		// FR.6.11-FR.6.19, FR.6.22: the docked shell's layout. The docking area of the main window registers with the host; the layout is remembered unless this is a test window without a test data root.
		services.AddSingleton<ShellLayoutHost>();
		services.AddSingleton<IShellLayout>(sp => sp.GetRequiredService<ShellLayoutHost>());
		services.AddSingleton(sp => new ShellLayoutMemory(sp.GetRequiredService<IClientSettingsStore>(), sp.GetRequiredService<IClientStateStore>(), !options.TestWindow || options.DataRoot != null));
		services.AddSingleton<IShellModule, ShellLayoutModule>();
		services.AddSingleton<IShellModule, ChromeShellModule>();

		// W1b: the Focus item sound (FR.22). A test window never plays one (the sound is the one thing an off-screen window cannot hide).
		if (options.TestWindow)
			services.AddSingleton<ISoundPlayer, SilentSoundPlayer>();
		else
			services.AddSingleton<ISoundPlayer, WinmmSoundPlayer>();

		services.AddSingleton<IHostedService, FocusItemSoundHost>();
		services.AddSingleton<IHostedService, DesktopPresenceHost>(); // the screensaver state goes to the daemon: the phone is pushed only while the desktop is away

		services.AddSingleton<WindowPlacementClamper>();
		services.AddSingleton<Win32WindowPlacement>();
		services.AddSingleton<IHostedService>(sp => new UiWatchdogService(dispatcher, sp.GetRequiredService<ILogger<UiStallMonitor>>()));
		services.AddSingleton<MainViewModel>();
		services.AddSingleton<MainWindow>();
	}

	/// <summary>
	/// FR.29 / FR.27 preview windows. Singletons, each the one owner of its kind per app: the settings service (one source of truth over the client settings store),
	/// the router (owns every preview window and the mode state), the monitor watcher (one set of OS notifications), the browser environment (one WebView2 profile for all windows).
	/// The matcher, planner and the two factories hold no state; they are singletons only because nothing needs more than one. The factories resolve lazily from the provider, so they add no cycle.
	/// </summary>
	private static void RegisterPreviewWindows(IServiceCollection services, StartupOptions options)
	{
		if (options.TestMonitorCount is { } monitors)
			services.AddSingleton<IMonitorWatcher>(new ScriptedMonitorWatcher(monitors));
		else
			services.AddSingleton<IMonitorWatcher, Win32MonitorWatcher>(); // disposed with the container at shutdown
		services.AddSingleton<IPreviewSettingsService, PreviewSettingsService>();
		services.AddSingleton<PreviewGroupMatcher>();
		services.AddSingleton<PreviewPlacementPlanner>();
		services.AddSingleton<IFloatingPanelPlacement>(sp => new FloatingPanelPlacement(sp.GetRequiredService<Win32WindowPlacement>(), sp.GetRequiredService<IMonitorWatcher>(), sp.GetRequiredService<PreviewPlacementPlanner>()));   // floating docked panels follow the preview windows' placement rules (FR.29.16)
		services.AddSingleton<IPreviewRouter, PreviewRouter>(); // disposed with the container at shutdown; CloseAllForExit runs from MainWindow.Closed
		services.AddSingleton<IPreviewWindowFactory, PreviewWindowFactory>();
		services.AddSingleton<DockingSurfaceHost>(); // the main window's docking area registers itself here (FR.29.19)
		services.AddSingleton<IPreviewDockFactory, PreviewDockFactory>();
		services.AddSingleton<IPreviewContentFactory, PreviewContentFactory>();
		services.AddSingleton<BrowserEnvironmentProvider>();
		services.AddSingleton<BrowserNavigationPolicy>();
		services.AddSingleton<IBrowserDataCleaner, BrowserDataCleaner>();
		services.AddSingleton<ITiffConverter, WicTiffConverter>();
	}

	/// <summary>
	/// The restarter is offered only where the client can bring a host back: with the real launcher. A client run from a build output (rule A15), or in a custom environment,
	/// has the no-op launcher, and a restart there would end the daemon and leave nobody to start one.
	/// </summary>
	public static DaemonRestarter? RestarterFor(IDaemonHostLauncher launcher, Func<DaemonRestarter> create) => launcher is DaemonHostLauncher ? create() : null;

	/// <summary>The "daemon is older than the build" check and the one-click restart: only in the real environment and from the run folder.</summary>
	private static DaemonRestarter CreateRestarter(IServiceProvider sp, AppPaths paths, StartupOptions options)
	{
		var sourceLocation = new SourceBuilds(Path.Combine(paths.DataRoot, Constants.Switch.AppSettingsFileName)).ReadSourceLocation();
		var scriptDirectory = Path.GetTempPath();
		var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, Constants.Switch.WpfExeName);
		var restarter = new ScriptClientRestarter(new PowerShellScriptLauncher(), scriptDirectory, exe, options.Arguments, Environment.ProcessId,
			() =>
			{
				sp.GetService<ILiveUpdate>()?.MarkRestarting(); // a restart script is waiting: the exit must not start a copy-only script beside it
				System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() => System.Windows.Application.Current.Shutdown()));
			});
		return new DaemonRestarter(sourceLocation, new ProcessDaemonBuildProbe(), sp.GetRequiredService<IDialogService>(), new NamedEventHostExitSignal(),
			new ProcessExitWaiter(), restarter, Constants.Switch.DaemonExitTimeout, sp.GetRequiredService<ILoggerFactory>().CreateLogger<DaemonRestarter>(),
			Path.Combine(AppContext.BaseDirectory.TrimEnd('\\', '/'), Constants.Switch.HostFolderName),
			new DaemonChangeDetector(new AssemblyDaemonCommitReader(), new ProcessGitRunner(), new DaemonSourcePathResolver(), Constants.Switch.GitCheckTimeout),
			sp.GetRequiredService<IDaemonHostLauncher>());
	}

	/// <summary>The running client's update check, notice and copy-on-exit: only in the real environment and from the run folder.</summary>
	private static ILiveUpdate CreateLiveUpdate(IServiceProvider sp, AppPaths paths, StartupOptions options, UpdateSource source)
	{
		var sourceLocation = new SourceBuilds(Path.Combine(paths.DataRoot, Constants.Switch.AppSettingsFileName)).ReadSourceLocation();
		var loggers = sp.GetRequiredService<ILoggerFactory>();
		Action shutdown = () => System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() => System.Windows.Application.Current.Shutdown()));
		if (source == UpdateSource.SourceTree)
		{
			var updater = new WpfSelfUpdater(AppContext.BaseDirectory, sourceLocation, new PowerShellScriptLauncher(), Path.GetTempPath(), loggers.CreateLogger<WpfSelfUpdater>(), new MutexHostPresence());
			return new LiveUpdateService(updater, sp.GetRequiredService<UpdateNoticeViewModel>(), sp.GetRequiredService<IUiDispatcher>(), options.Arguments,
				shutdown, Constants.Switch.UpdateCheckInterval, Environment.ProcessId, loggers.CreateLogger<LiveUpdateService>());
		}

		// FR.35: no source tree, so releases. The source-tree updater is not even created here.
		var releaseUpdater = new WpfSelfUpdater(AppContext.BaseDirectory, null, new PowerShellScriptLauncher(), Path.GetTempPath(), loggers.CreateLogger<WpfSelfUpdater>(), new MutexHostPresence());
		var http = new HttpClient { Timeout = Constants.Release.DownloadTimeout };
		var store = new PendingReleaseStore(paths.UpdatesDirectory, loggers.CreateLogger<PendingReleaseStore>());
		return new ReleaseUpdateService(new GitHubReleaseChecker(http, loggers.CreateLogger<GitHubReleaseChecker>()), new ReleaseStager(http, store, loggers.CreateLogger<ReleaseStager>()), store,
			releaseUpdater, sp.GetRequiredService<UpdateNoticeViewModel>(), sp.GetRequiredService<IUiDispatcher>(), options.Arguments, shutdown, Constants.Release.CheckInterval,
			Environment.ProcessId, AppVersion.Read() ?? new Version(), loggers.CreateLogger<ReleaseUpdateService>());
	}

	/// <summary>The launcher of the Avalonia background host (A23 Q6): real only in the real environment and only when running from the run folder (rule A15).</summary>
	private static IDaemonHostLauncher CreateHostLauncher(IServiceProvider sp, AppPaths paths, StartupOptions options)
	{
		var runFolder = AppContext.BaseDirectory.TrimEnd('\\', '/');
		if (!options.AutoStartHostEnabled || SourceBuilds.IsBuildOutput(runFolder))
			return new NoDaemonHostLauncher();

		var sourceLocation = new SourceBuilds(Path.Combine(paths.DataRoot, Constants.Switch.AppSettingsFileName)).ReadSourceLocation();
		return new DaemonHostLauncher(runFolder, sourceLocation, new ProcessHostStarter(), new MutexHostPresence(), TimeProvider.System,
			Constants.Switch.HostStartCooldown, sp.GetRequiredService<ILoggerFactory>().CreateLogger<DaemonHostLauncher>(),
			isEnabled: IsHostStartEnabled(sp.GetRequiredService<IClientSettingsStore>()),
			isElevated: IsHostStartElevated(sp.GetRequiredService<IClientSettingsStore>()),
			releaseStore: new PendingReleaseStore(paths.UpdatesDirectory, sp.GetRequiredService<ILoggerFactory>().CreateLogger<PendingReleaseStore>()));
	}

	/// <summary>The setting "Start the background daemon when none is running", read at every call so a change in Settings counts at once (off by default).</summary>
	public static Func<bool> IsHostStartEnabled(IClientSettingsStore store) => () => store.Get<DaemonHostSettings>().StartBackgroundDaemon;

	/// <summary>The setting "Start daemon elevated" (FR.32.10), read at every start of the host (off by default).</summary>
	public static Func<bool> IsHostStartElevated(IClientSettingsStore store) => () => store.Get<DaemonHostSettings>().StartDaemonElevated;
}
