using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using TessynDesktop.Models;
using TessynDesktop.Services;

namespace TessynDesktop;

/// <summary>
/// The windowless daemon host (<c>TessynDesktop.exe --background</c>, decision A23 Q6, A47): builds the services, starts the daemon pieces and runs a
/// message loop that owns only the tray icon (tooltip and Exit). The process lives until the tray's Exit, a client's request through the named exit event,
/// or a system shutdown. The WPF client is the only user interface; this host has none.
/// </summary>
public sealed class DaemonHost
{
	public static IServiceProvider Services { get; private set; } = null!;

	private readonly BackgroundHostOptions _options;
	private static string? _daemonFileOverride;
	private HostTray? _tray; // kept so the tray icon is not collected
	private DaemonHostExitListener? _exitListener;

	/// <param name="options">The start options. Without <c>--background</c> (an old shortcut) the host starts anyway and says so in the log; <c>--data-root</c> and <c>--daemon-file</c> move all its data.</param>
	public DaemonHost(BackgroundHostOptions options)
	{
		_options = options;
	}

	/// <summary>Starts everything and runs the message loop until the host exits. Call on the main (STA) thread.</summary>
	public int Run()
	{
		// First of all: the unhandled-exception mode cannot be changed once any Control exists on the thread (the dispatcher below creates one).
		Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
		Application.EnableVisualStyles();
		Application.SetCompatibleTextRenderingDefault(false);

		// Before any service or log file: every path of the daemon's data hangs off the data root.
		if (!string.IsNullOrEmpty(_options.DataRoot))
			Constants.DataRoot = Path.GetFullPath(_options.DataRoot);
		_daemonFileOverride = string.IsNullOrEmpty(_options.DaemonFile) ? null : Path.GetFullPath(_options.DaemonFile);

		// The message loop thread is the host's "UI thread": the tray lives on it, and the log enricher, watchdog and inspector refer to it.
		var uiThread = new UiThreadTracker();
		uiThread.CaptureCurrentThread();
		var dispatcher = new WinFormsUiDispatcher();

		var logLevel = new LoggingLevelSwitch(LogEventLevel.Information);
		ConfigureLogging(uiThread, logLevel);
		ConfigureGlobalExceptionHandlers();
		// FR.36.1: at logoff or shutdown Windows ends the daemon before its claude and node children, so the journal is frozen before they can end their turns.
		ShutdownPriority.Apply();
		if (!_options.IsBackground)
			Log.Information("Started without --background; starting as the background daemon host (an old shortcut still works)");

		var services = new ServiceCollection();
		ConfigureServices(services, uiThread, dispatcher);
		Services = services.BuildServiceProvider();

		var appSettings = Services.GetRequiredService<IAppSettingsService>();
		appSettings.Load();

		// Verbose logging is read once, after settings load.
		var diagnosticsSettings = appSettings.Settings.Diagnostics;
		if (diagnosticsSettings.VerboseLogging)
			logLevel.MinimumLevel = LogEventLevel.Debug;
		if (diagnosticsSettings.Enabled)
		{
			Services.GetRequiredService<IProcessMetricsSampler>().Start();
			Services.GetRequiredService<IUiHangWatchdog>().Start();
		}

		// One-time identity migration: populate ExternalId from ClaudeSessionId
		var migration = new SessionIdentityMigration(appSettings);
		migration.MigrateAll();

		// The registry backfills NodeId/AgentToken from the saved tree before any client asks for it.
		Services.GetRequiredService<IDaemonClient>().LoadFromSettings();

		// A click on a toast of this host has nothing to open: the host has no window. Registering a handler keeps Windows from treating the click as an
		// activation nobody listens to (it could start a second host, which the guard would end at once); the WPF client shows its own toasts when it is connected.
		Services.GetRequiredService<INotificationService>().RegisterActivationHandler(nodeId => Log.Debug("Toast clicked for {NodeId}; the host has no window to show it in", nodeId));

		// FR.32.17: the host never updates itself. Only the WPF launcher writes the host folder, after the old host has exited.

		// FR.12.13: the local Ollama models are looked up once on each startup, in the background (the Avalonia window used to start this).
		_ = Services.GetRequiredService<IClaudeModelService>().EnsureModelsLoadedAsync();

		// FR.12.39: the scheduler releases a hold, so it exists even when the agent tools are off.
		_ = Services.GetRequiredService<ISchedulerService>();
		_ = Services.GetRequiredService<RunningTurnInjector>(); // FR.12.41: watches the queue from here on

		// Start agent MCP server and scheduler (FR.14, FR.15).
		if (appSettings.Settings.AgentToolsEnabled)
		{
			var mcpServer = Services.GetRequiredService<IAgentMcpServer>();
			mcpServer.Start();
			// Publish endpoint, pid and run id for client processes (the token stays in its DPAPI file).
			// FR.14.14: only a live address is published; with no open listener a file left by an earlier run is removed.
			Services.GetRequiredService<DaemonDiscoveryFile>().Publish(mcpServer.Port);
			Services.GetRequiredService<ISchedulerService>().Start();
			Services.GetRequiredService<ISkillProvisioningService>().ProvisionAll();
			// FR.33.2: the GPT catalog from its cache, refreshed in the background when it is older than 24 hours.
			_ = Services.GetRequiredService<TessynDesktop.Codex.ICodexModelCatalog>().StartAsync();
		}

		// Start the Telegram Bridge (FR.21) — independent toggle from AgentToolsEnabled.
		if (appSettings.Settings.TelegramEnabled)
			Services.GetRequiredService<ITelegramBridgeService>().Start();

		// FR.23.19: Focus reply drafts follow the ledger and the session files. Never allowed to break start-up.
		try
		{
			Services.GetRequiredService<FocusDraftLifecycle>().Start();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Could not start the Focus draft lifecycle");
		}

		// FR.15.18: reconcile the run folders of the last run, then watch them. Never allowed to break start-up.
		try
		{
			Services.GetRequiredService<IElevatedRunService>().Start();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Could not start the elevated run service");
		}

		// FR.36.3: the orderly stop cancels this before it marks the journal, so no new resume starts once the stop begins.
		var recoveryCts = new System.Threading.CancellationTokenSource();

		// FR.36.3: the recovery pass runs in the background, after the scheduler and the elevated-run reconcile. It must never stop the daemon from
		// starting, so the service is resolved inside the task and everything is caught and logged.
		_ = Task.Run(async () =>
		{
			try
			{
				await Services.GetRequiredService<ITurnRecoveryService>().RunAsync(recoveryCts.Token);
			}
			catch (OperationCanceledException)
			{
				Log.Information("Turn recovery was stopped by the shutdown; the records not yet handled stay for the next start");
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Turn recovery did not run");
			}
		});

		// FR.34.32: the five-minute poll of the tracked providers' usage while a tracked session runs. Never allowed to break start-up.
		try
		{
			Services.GetRequiredService<TessynDesktop.Services.ApiModels.ProviderUsageService>().Start();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Could not start the provider usage poller");
		}

		// FR.22: the Focus item sound (the host plays it, or a presenting client does). Never allowed to break start-up.
		try
		{
			Services.GetRequiredService<FocusItemSoundNotifier>().Start();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Could not start the Focus item sound");
		}

		// Web Push: a new Focus item is announced to the relay as attention.posted. Never allowed to break start-up.
		try
		{
			Services.GetRequiredService<FocusPostedPublisher>().Start();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Could not start the Focus push publisher");
		}

		// Remote API (web client): publish the daemon's events as remote notifications. Never allowed to break start-up.
		try
		{
			Services.GetRequiredService<IRemoteNotificationPublisher>().Start();
			Services.GetRequiredService<ISessionResumabilityCache>().Start();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Could not start the remote notification publisher");
		}

		// Web relay link: independent of AgentToolsEnabled; a no-op unless web-relay.dat is present and enabled.
		try
		{
			Services.GetRequiredService<IRelayConnectorService>().Start();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Could not start the relay connector");
		}

		// Repair session files corrupted by the auto-compaction bug (one-time on startup). It reads every session file (15-30 s cold, ISSUE.016),
		// so it runs off the message loop thread; a repaired file only had zero parseable entries.
		var fileService = Services.GetRequiredService<ISessionFileService>();
		var timer = Services.GetRequiredService<IOperationTimer>();
		_ = Task.Run(() =>
		{
			try
			{
				int repaired;
				using (timer.Measure(Constants.Diagnostics.Operation.RepairCompactions, Constants.Diagnostics.WarnThresholds.UiLoadMs))
					repaired = fileService.RepairCorruptedCompactions();
				if (repaired > 0)
					Log.Information("Repaired {Count} session file(s) with corrupted compaction format", repaired);
			}
			catch (Exception ex)
			{
				Log.Warning(ex, "Session file compaction repair failed");
			}
		});

		// A23 Q6: the daemon without a window or taskbar entry. The process lives until the tray icon's Exit (or a system shutdown).
		var processManager = Services.GetRequiredService<IClaudeProcessManager>();
		var engines = Services.GetRequiredService<ISessionEngineRouter>();
		var context = new ApplicationContext();
		// FR.36.1: the journal is marked and frozen before the processes are stopped, so the turns that end by it are kept for the next run.
		var orderlyStop = new OrderlyStop(Services.GetRequiredService<ITurnJournal>(), engines.TerminateAll, recoveryCts);
		// The journal is also frozen when the Windows session ends: at WM_QUERYENDSESSION, lifted again if the shutdown is cancelled. A regular hidden
		// top-level window on this (the UI) thread, created before Application.Run; a message-only window would not get these broadcasts.
		var sessionEnd = new SessionEndWindow();
		var journalFreeze = new JournalFreezeOnSessionEnd(sessionEnd, Services.GetRequiredService<ITurnJournal>());
		// Exit (tray, or a client's request through the named event) terminates the active sessions the way the old window's close did.
		var exit = new DaemonHostExit(
			() => processManager.ActiveProcessCount, HostTray.ConfirmAsync,
			orderlyStop.Run,
			() => dispatcher.Post(context.ExitThread),
			ex => Log.Error(ex, "Terminating the sessions failed; shutting down anyway"));
		_tray = new HostTray(exit);
		_exitListener = new DaemonHostExitListener(_options.ExitEventName);
		_exitListener.Start(() => dispatcher.Post(exit.Exit));
		Log.Information("Running as the background daemon host (no main window)");

		// Build/refresh the cross-project session search index in the background (Stage 6).
		// Runs the throttled upkeep (migrate, reindex, purge, optimize); any failure is logged, never left unobserved.
		_ = Services.GetRequiredService<IDaemonClient>().ReindexSessionsAsync().ContinueWith(
			t => Log.Error(t.Exception!.GetBaseException(), "Session index upkeep failed at startup"),
			System.Threading.CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
		Services.GetRequiredService<ISessionIndexUpdater>().Start();

		Application.Run(context);

		_exitListener.Dispose();
		journalFreeze.Dispose();
		sessionEnd.Dispose();
		_tray.Dispose();
		StopServices(appSettings, diagnosticsSettings.Enabled);
		return 0;
	}

	private static void StopServices(IAppSettingsService appSettings, bool diagnosticsEnabled)
	{
		if (diagnosticsEnabled)
		{
			Services.GetRequiredService<IUiHangWatchdog>().Dispose();
			Services.GetRequiredService<IProcessMetricsSampler>().Dispose();
		}
		Services.GetRequiredService<ISessionIndexUpdater>().Stop();
		if (appSettings.Settings.AgentToolsEnabled)
		{
			Services.GetRequiredService<DaemonDiscoveryFile>().Clear();
			Services.GetRequiredService<IAgentMcpServer>().Stop();
			Services.GetRequiredService<ISchedulerService>().Stop();
		}
		if (appSettings.Settings.TelegramEnabled)
			Services.GetRequiredService<ITelegramBridgeService>().Stop();
		Services.GetRequiredService<IElevatedRunService>().Stop();
		try
		{
			Services.GetRequiredService<IRelayConnectorService>().Stop();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Could not stop the relay connector");
		}
	}

	private static void ConfigureGlobalExceptionHandlers()
	{
		var exceptions = new GlobalExceptionLogger();
		AppDomain.CurrentDomain.UnhandledException += exceptions.OnAppDomainUnhandled;
		TaskScheduler.UnobservedTaskException += exceptions.OnUnobservedTaskException;
		// Log only: the exception is deliberately not marked Handled, so behaviour is unchanged.
		// The unhandled-exception mode is set at the very start of Run (it cannot change once a Control exists).
		Application.ThreadException += (_, e) => exceptions.OnUiThreadException(e.Exception);
	}

	private static void ConfigureLogging(IUiThreadTracker uiThread, LoggingLevelSwitch logLevel)
	{
		var logDir = Path.Combine(Constants.DataRoot, Constants.Diagnostics.LogsFolderName);

		Directory.CreateDirectory(logDir);

		Log.Logger = new LoggerConfiguration()
			.MinimumLevel.ControlledBy(logLevel)
			.Enrich.With(new UiThreadLogEventEnricher(uiThread))
			.WriteTo.File(
				Path.Combine(logDir, Constants.Diagnostics.LogFileName),
				rollingInterval: RollingInterval.Day,
				fileSizeLimitBytes: Constants.Diagnostics.LogFileSizeLimitBytes,
				rollOnFileSizeLimit: true,
				retainedFileCountLimit: Constants.Diagnostics.LogRetainedFileCount,
				outputTemplate: Constants.Diagnostics.LogOutputTemplate)
			.CreateLogger();

		Log.Information("TessynDesktop starting up. Logs: {LogDir}", logDir);
	}

	private static void ConfigureServices(IServiceCollection services, IUiThreadTracker uiThread, IUiDispatcher dispatcher)
	{
		services.AddSingleton(dispatcher);

		// D1 diagnostics. Singletons because each owns shared state or a background thread/timer: the UI-thread id holder
		// (read by the log enricher, watchdog, timer and inspector), the operation timer (the current UI operation), the
		// inspector (its one-capture-at-a-time guard), the sampler (timer + CPU baseline) and the watchdog (its thread).
		// Appsettings are already loaded when these are first resolved, so the settings section is the loaded instance.
		services.AddSingleton(uiThread);
		services.AddSingleton(sp => sp.GetRequiredService<IAppSettingsService>().Settings.Diagnostics ?? new DiagnosticsSettingsModel());
		services.AddSingleton<IOperationTimer, OperationTimer>();
		services.AddSingleton<IRuntimeInspector, ClrMdRuntimeInspector>();
		services.AddSingleton<IProcessMetricsSampler, ProcessMetricsSampler>();
		services.AddSingleton<IUiHangWatchdog, UiHangWatchdog>();
		services.AddTransient<IDiagnosticsArtifactStore, DiagnosticsArtifactStore>();
		services.AddTransient<DiagnosticsToolHandler>();
		services.AddSingleton<IAppSettingsService, AppSettingsService>();
		services.AddSingleton<IDirectoryLabelService, DirectoryLabelService>();
		services.AddSingleton<ISessionFileService, SessionFileService>();
		// FR.23 — Singletons: the service owns the ledger cache and serialises writes (one instance shared by
		// AgentMcpServer, SessionTurnService and InProcDaemonClient); the store is stateless but shared with it.
		services.AddSingleton<AttentionLedgerStore>();
		services.AddSingleton<IAttentionService, AttentionService>();
		// FR.15.16-FR.15.19 — Singletons: the elevated-run service owns the request records, the one lock of the transitions and the polling timer; the channels
		// are the stateless Telegram plus desktop fan-out of notify_user, shared so that the request of an elevated run uses the very same one.
		services.AddSingleton<IUserMessageChannels, UserMessageChannels>();
		services.AddSingleton<IElevatedRunService, ElevatedRunService>();
		// FR.24 — Singletons for the same reason: the service owns the tag cache, the workspace map and the write lock.
		services.AddSingleton<SessionTagStore>();
		services.AddSingleton<ISessionTagService, SessionTagService>();
		services.AddSingleton<IDraftService, DraftService>();
		services.AddSingleton<FocusItemSoundNotifier>(); // FR.22: the Focus item sound follows new items only
		services.AddSingleton<FocusPostedPublisher>();   // Web Push: attention.posted for new items only (same lifetime as the sound notifier)
		services.AddSingleton<FocusDraftLifecycle>(); // FR.23.19: removes a Focus reply draft when its item closes or its session is deleted
		services.AddSingleton<ClaudeProcessLauncher>();
		services.AddSingleton<IClaudeProcessManager, ClaudeProcessManager>();
		services.AddSingleton<IClaudeStreamingSessionManager, ClaudeStreamingSessionManager>();
		// FR.33.1: the session engines behind one seam (today only Claude). Singletons: the engine holds the retry state of the turns running in
		// persistent processes, and the router is the one list of engines every caller asks.
		services.AddSingleton<ISessionEngine, ClaudeSessionEngine>();
		// FR.33: the Codex engine. Singletons: the pool owns the one app-server process per Codex profile that every Codex session of that
		// profile shares (FR.33.6); the engine holds each node's running turn (Stop), its queued corrections, the thread names it set and the
		// idle-unload timers. The config builder is stateless, so it is Transient.
		services.AddSingleton<TessynDesktop.Codex.CodexHostPool>();
		services.AddTransient<TessynDesktop.Codex.CodexThreadConfigBuilder>();
		// FR.33.5: Singleton, it owns the sign-ins in progress and each profile's sign-in and auth-error state, and watches every host for
		// account/updated. The resolver (pins, inherit rule) is stateless.
		services.AddSingleton<TessynDesktop.Codex.ICodexProfileService, TessynDesktop.Codex.CodexProfileService>();
		services.AddTransient<TessynDesktop.Codex.ICodexProfileResolver, TessynDesktop.Codex.CodexProfileResolver>();
		services.AddTransient<TessynDesktop.Codex.ICodexProfileSelector, TessynDesktop.Codex.CodexProfileResolver>();
		// FR.33.2: Singleton, it holds the GPT list and its on-disk cache. The merged catalog and the model->engine selector are stateless.
		services.AddSingleton<TessynDesktop.Codex.ICodexModelCatalog, TessynDesktop.Codex.CodexModelCatalog>();
		services.AddTransient<ISessionModelCatalog, SessionModelCatalog>();
		services.AddTransient<ISessionEngineSelector, ModelEngineSelector>();
		// FR.33.21: Singleton, it keeps the cached probe of ClaudePath. The policy is stateless.
		services.AddSingleton<IClaudeCliAvailability, ClaudeCliAvailability>();
		services.AddTransient<IEngineFallbackPolicy, EngineFallbackPolicy>();
		// FR.33.10: Singleton, it keeps each ChatGPT profile's last plan reading (merged from the hosts' notifications); it is the Codex usage
		// source of usage.get.
		services.AddSingleton<TessynDesktop.Codex.CodexUsageService>();
		services.AddSingleton<IEngineUsageSource>(sp => sp.GetRequiredService<TessynDesktop.Codex.CodexUsageService>());
		// FR.34.28-FR.34.33: Singleton, the tracked providers' (Venice, OpenRouter) per-model usage source of usage.get.
		services.AddSingleton<TessynDesktop.Services.ApiModels.ProviderUsageService>(sp => new TessynDesktop.Services.ApiModels.ProviderUsageService(
			sp.GetRequiredService<TessynDesktop.Services.ApiModels.IApiKeyStore>(),
			sp.GetRequiredService<TessynDesktop.Services.ApiModels.IApiModelRegistry>(),
			sp.GetRequiredService<ISessionRegistry>(),
			sp.GetRequiredService<ISessionModelSettings>()));
		services.AddSingleton<IEngineUsageSource>(sp => sp.GetRequiredService<TessynDesktop.Services.ApiModels.ProviderUsageService>());
		// FR.33.14, FR.33.17: stateless.
		services.AddTransient<IModelTierResolver, ModelTierResolver>();
		// FR.16.8: the reach table is stateless and reads the stored table on every call.
		services.AddTransient<IOrchestrationReachTable, OrchestrationReachTable>();
		// FR.16.10: a Singleton, because it holds the per-node model of the running turns that both turn services and the MCP server share.
		services.AddSingleton<ITurnModelRegistry, TurnModelRegistry>();
		// FR.36: the turn journal is a Singleton (one folder, one lock, one index of running turns); recovery runs once per daemon run. The resumed-turn
		// router (IResumedTurnRouter, FR.36.5) is registered by the routing work.
		services.AddSingleton<ITurnJournal, TurnJournal>();
		services.AddSingleton<IProcessIdentityChecker, ProcessIdentityChecker>();
		services.AddSingleton<IBootTimeProvider, BootTimeProvider>();
		services.AddSingleton<ITurnRecoveryService, TurnRecoveryService>();
		services.AddTransient<IOrchestrationPolicy, OrchestrationPolicy>();
		services.AddTransient<TessynDesktop.Codex.CodexSettingsService>();
		// FR.33 phase 5a (tdcp-spec 10.A14): client.hello's engines is stateless. The ChatGPT profile administration is a Singleton: it subscribes to
		// the profile service's auth-error event for the daemon's life (each change is a profiles.changed) and owns the background waits that turn a
		// finished sign-in into profiles.codexLoginCompleted.
		services.AddTransient<ISessionEngineAvailability, SessionEngineAvailability>();
		services.AddSingleton<TessynDesktop.Codex.ICodexProfileAdminService, TessynDesktop.Codex.CodexProfileAdminService>();
		services.AddSingleton<ISessionEngine, CodexSessionEngine>();
		services.AddSingleton<ISessionEngineRouter, SessionEngineRegistry>();
		services.AddSingleton<IClaudeSessionStatusService, ClaudeSessionStatusService>();
		services.AddSingleton<ISessionSearchService, SessionSearchService>();
		services.AddSingleton<IGitOriginService, GitOriginService>();
		services.AddSingleton<ICodeIndexService, CodeIndexService>();
		services.AddSingleton<IClaudeSessionImportService, ClaudeSessionImportService>();
		services.AddSingleton<IImportService, ImportService>(); // J4: the one import implementation (the import.* methods)
		services.AddSingleton<IClaudeAssistService, ClaudeAssistService>();
		services.AddSingleton<IClaudeProfileService, ClaudeProfileService>();
		services.AddSingleton<IOllamaModelService, OllamaModelService>();
		services.AddSingleton<IClaudeModelService, ClaudeModelService>();
		services.AddSingleton<IClaudeUsageService, ClaudeUsageService>();
		services.AddSingleton<ITreeSessionIdSource, TreeSessionIdSource>();
		services.AddSingleton<IClaudeSessionIndexService, ClaudeSessionIndexService>();
		services.AddSingleton<ISessionIndexUpdater, SessionIndexUpdater>();
		services.AddSingleton<ISessionRegistry, SessionRegistry>();
		// ISSUE.013: profile pins by ProfileId, the session migration between profile stores and the profile.switch tree operation.
		services.AddSingleton<IProfileResolver, ProfileResolver>();
		services.AddSingleton<IClaudeSessionMigrator, ClaudeSessionMigrator>();
		services.AddSingleton<IProfileSwitchService, ProfileSwitchService>();

		// External MCP Server Registry (FR.20).
		services.AddSingleton<System.Net.Http.HttpClient>();
		services.AddSingleton<IMcpTokenStore, McpTokenStore>();

		// API models (FR.34): the key store, the definition registry and the gateway tokens. IApiModelTester is added by the gateway.
		services.AddSingleton<TessynDesktop.Services.ApiModels.IApiKeyStore, TessynDesktop.Services.ApiModels.ApiKeyStore>();
		services.AddSingleton<TessynDesktop.Services.ApiModels.IApiModelRegistry, TessynDesktop.Services.ApiModels.ApiModelRegistry>();
		services.AddSingleton<TessynDesktop.Services.ApiModels.IApiGatewayTokenRegistry, TessynDesktop.Services.ApiModels.ApiGatewayTokenRegistry>();
		// FR.34.10: the one route resolver (replaces the three Ollama-only copies).
		services.AddSingleton<IModelRouteResolver, ModelRouteResolver>();
		services.AddSingleton<TessynDesktop.Services.ApiModels.IApiModelUpstreamClientFactory, TessynDesktop.Services.ApiModels.ApiModelUpstreamClientFactory>();
		services.AddSingleton<TessynDesktop.Services.ApiModels.IApiModelGateway>(sp => new TessynDesktop.Services.ApiModels.ApiModelGateway(
			sp.GetRequiredService<TessynDesktop.Services.ApiModels.IApiModelRegistry>(),
			sp.GetRequiredService<TessynDesktop.Services.ApiModels.IApiKeyStore>(),
			sp.GetRequiredService<TessynDesktop.Services.ApiModels.IApiGatewayTokenRegistry>(),
			sp.GetRequiredService<TessynDesktop.Services.ApiModels.IApiModelUpstreamClientFactory>(),
			sp.GetRequiredService<IAppSettingsService>(),
			notices: new TessynDesktop.Services.ApiModels.ApiModelSessionNotices(
				sp.GetRequiredService<ISessionRegistry>(), sp.GetRequiredService<ISessionFileService>())));
		services.AddSingleton<TessynDesktop.Services.ApiModels.IApiModelTester, TessynDesktop.Services.ApiModels.ApiModelTester>();
		services.AddSingleton<IMcpOAuthService, McpOAuthService>();
		services.AddSingleton<IMcpConfigMerger, McpConfigMerger>();

		// Agent orchestration singletons (FR.14, FR.15).
		// Lazy<T> registrations break the circular dependency between ISessionTurnService ↔ IAgentMcpServer.
		// FR.12.38: one queue per session, shared by both turn paths, so a Stop finds everything in flight.
		services.AddSingleton<ISessionTurnQueue, SessionTurnQueue>();
		services.AddSingleton<FocusQueueTracker>();
		services.AddSingleton<ISessionStopService, SessionStopService>();
		services.AddSingleton<RunningTurnInjector>();
		services.AddSingleton(sp => new Lazy<ISessionStopService>(sp.GetRequiredService<ISessionStopService>));
		services.AddSingleton<IHeldDeliveries>(sp => (SchedulerService)sp.GetRequiredService<ISchedulerService>());
		services.AddSingleton(sp => new Lazy<IHeldDeliveries>(sp.GetRequiredService<IHeldDeliveries>));
		services.AddSingleton<ISessionTurnService, SessionTurnService>();
		services.AddSingleton<ISessionCompactionService, SessionCompactionService>();
		services.AddSingleton<ITurnEngine, TurnEngine>();
		services.AddSingleton<IAgentMcpServer, AgentMcpServer>();
		// FR.14.15: the one place that raises the alerts of schedules. Stateless, so transient; the channels are lazy because they reach back to the scheduler.
		services.AddTransient(sp => new ScheduleAlertService(sp.GetRequiredService<IAttentionService>(), sp.GetRequiredService<ISessionRegistry>(),
			new Lazy<IUserMessageChannels>(sp.GetRequiredService<IUserMessageChannels>)));
		services.AddSingleton<ISchedulerService, SchedulerService>();
		services.AddSingleton<IResumedTurnRouter, ResumedTurnRouter>();
		services.AddSingleton<ISkillProvisioningService, SkillProvisioningService>();
		// Package J2: the host's toast and completion sound stay silent while a connected client has registered to present them
		// (notifications.local). The presence registry is a singleton: registrations and open streams must be one shared state.
		services.AddSingleton<IClientPresenceRegistry, ClientPresenceRegistry>();
		services.AddSingleton<IDesktopPresence>(sp => (ClientPresenceRegistry)sp.GetRequiredService<IClientPresenceRegistry>()); // the same state: desktop screensaver reports ride on the client stream
		services.AddSingleton<WindowsNotificationService>();
		services.AddSingleton<INotificationAckBook, NotificationAckBook>();
		services.AddSingleton<INotificationService>(sp => new NotificationFanOut(
			sp.GetRequiredService<WindowsNotificationService>(), sp.GetRequiredService<IClientPresenceRegistry>(),
			sp.GetRequiredService<IRemoteEventBus>(), sp.GetRequiredService<IAppSettingsService>(), sp.GetRequiredService<INotificationAckBook>()));
		services.AddSingleton<SessionSoundService>();
		services.AddSingleton<ISessionSoundService>(sp => new PresenceAwareSessionSoundService(
			sp.GetRequiredService<SessionSoundService>(), sp.GetRequiredService<IClientPresenceRegistry>(), sp.GetRequiredService<INotificationAckBook>()));
		services.AddSingleton(sp => new Lazy<ISessionTurnService>(sp.GetRequiredService<ISessionTurnService>));
		services.AddSingleton(sp => new Lazy<IAgentMcpServer>(sp.GetRequiredService<IAgentMcpServer>));
		services.AddSingleton(sp => new Lazy<ISchedulerService>(sp.GetRequiredService<ISchedulerService>));

		// Telegram Notification Bridge (FR.21). Lazy<ITelegramBridgeService> breaks the circular
		// dependency between ISessionTurnService (topic-ensure hook) ↔ ITelegramBridgeService (turn runner).
		services.AddSingleton<ITelegramTokenStore, TelegramTokenStore>();
		services.AddSingleton<ITelegramClient, TelegramClient>();
		services.AddSingleton<ITelegramBridgeService, TelegramBridgeService>();
		services.AddSingleton(sp => new Lazy<ITelegramBridgeService>(sp.GetRequiredService<ITelegramBridgeService>));

		// UI/daemon boundary (Stage 4): the UI talks to the daemon-owned domain through IDaemonClient.
		// In-process today; swapped for a TDCP wire adapter in Stage 5 with no ViewModel changes.
		services.AddSingleton<IDaemonClient, InProcDaemonClient>();

		// TDCP control surface (Stage 5a): co-hosted with AgentMcpServer on the /tdcp path.
		// The token is generated once on first run and kept in a DPAPI-protected file (never in appsettings.json); a token from an
		// older appsettings.json is moved there once so it does not change. daemon.json tells client processes where to connect.
		services.AddSingleton<ITdcpTokenStore, TdcpTokenStore>();
		services.AddSingleton(sp => _daemonFileOverride == null
			? new DaemonDiscoveryFile(sp.GetRequiredService<IDaemonRunInfo>(), sp.GetRequiredService<ITdcpTokenStore>())
			: new DaemonDiscoveryFile(sp.GetRequiredService<IDaemonRunInfo>(), sp.GetRequiredService<ITdcpTokenStore>(), _daemonFileOverride));
		services.AddSingleton(sp =>
		{
			var token = TdcpTokenProvider.GetOrCreate(sp.GetRequiredService<ITdcpTokenStore>(), sp.GetRequiredService<IAppSettingsService>());
			return new TdcpServer(sp.GetRequiredService<IDaemonClient>(), sp.GetRequiredService<TdcpDispatcher>(), token,
				sp.GetRequiredService<IEventLog>(), sp.GetRequiredService<IDaemonRunInfo>(), sp.GetRequiredService<IClientPresenceRegistry>());
		});

		// Remote API foundation (web client). Singletons, each because it owns state that must be shared and survive the call:
		// the dispatcher (the method table built once from every IRemoteRpcModule), ClientRpcModule (the per-run id client.hello
		// reports), the event bus (subscribers and pending coalescing timers), the tree-version and epoch trackers (counters shared
		// by notifications and queries), the activity service (its per-file cache) and the publisher (its event subscriptions).
		// The loopback module and the state builder hold no state, so they are transient.
		services.AddTransient<IRemoteRpcModule, TdcpLoopbackRpcModule>();
		services.AddSingleton<IRemoteRpcModule, ClientRpcModule>(); // gets the shared IDaemonRunInfo and IEventLog from DI
		services.AddSingleton<TdcpDispatcher>();
		services.AddTransient<IRemoteRpcModule, SessionCompactRpcModule>();
		services.AddTransient<IRemoteRpcModule, ElevatedRunRpcModule>(); // tdcp-spec 10.A13: elevated.*, loopback only
		services.AddTransient<IRemoteRpcModule, ProfileRpcModule>();
		services.AddTransient<IRemoteRpcModule, SessionProfileRpcModule>(); // session.switchProfile: the remote (web) form of profile.switch, no local paths
		// Package J3: settings sections, profile administration and sounds. The profile service is shared with the settings modules;
		// the three modules are loopback only. The section service is a singleton: it owns the per-section versions and the Saved subscription.
		services.AddSingleton<IProfileAdminService, ProfileAdminService>();
		services.AddSingleton<ISettingsSection, GeneralSettingsSection>();
		services.AddSingleton<ISettingsSection, NotificationsSettingsSection>();
		services.AddSingleton<ISettingsSection, TelegramSettingsSection>();
		services.AddSingleton<ISettingsSectionService, SettingsSectionService>();
		services.AddTransient<IRemoteRpcModule, SettingsRpcModule>();
		services.AddTransient<IRemoteRpcModule, ProfileAdminRpcModule>();
		services.AddTransient<IRemoteRpcModule, SoundRpcModule>();
		// Package J3 part 2: the MCP registry (a singleton: it guards the running authorizations), Telegram, relay and
		// model refresh methods; every module is loopback only.
		services.AddSingleton<IMcpRegistryService, McpRegistryService>();
		services.AddTransient<IRemoteRpcModule, McpRegistryRpcModule>();
		services.AddTransient<IRemoteRpcModule, ApiModelsRpcModule>();   // FR.34.5: apiKeys.* and apiModels.* (loopback only)
		services.AddTransient<IRemoteRpcModule, TelegramSettingsRpcModule>();
		services.AddTransient<IRemoteRpcModule, RelaySettingsRpcModule>();
		services.AddSingleton(sp => new Lazy<IRelayConnectorService>(sp.GetRequiredService<IRelayConnectorService>)); // the connector needs the dispatcher, which needs this module
		services.AddTransient<IRemoteRpcModule, ModelsRpcModule>();
		// Package J4: global search, session import (the service is the one registered with the Claude session services above), schedules, the attention
		// list of all sessions and the daemon health; every module is loopback only. The search and health services hold state (a running rescan, the start time).
		services.AddSingleton<ISessionIndexActivity>(sp => (ClaudeSessionIndexService)sp.GetRequiredService<IClaudeSessionIndexService>());
		services.AddSingleton<IGlobalSearchService, GlobalSearchService>();
		services.AddTransient<IScheduleApiService, ScheduleApiService>();
		services.AddTransient<IAttentionOverviewService, AttentionOverviewService>();
		services.AddSingleton<IDaemonHealthService, DaemonHealthService>();
		services.AddTransient<IRemoteRpcModule, ImportRpcModule>();
		services.AddTransient<IRemoteRpcModule, SearchRpcModule>();
		services.AddTransient<IRemoteRpcModule, ScheduleRpcModule>();
		services.AddTransient<IRemoteRpcModule, DaemonHealthRpcModule>();
		services.AddSingleton<IRemoteEventBus, RemoteEventBus>();
		services.AddSingleton<IEventLog, EventLog>();
		services.AddSingleton<IDaemonRunInfo, DaemonRunInfo>();
		services.AddSingleton<ITreeVersionTracker, TreeVersionTracker>();
		services.AddSingleton<ISessionEpochTracker, SessionEpochTracker>();
		services.AddSingleton<ISessionActivityService, SessionActivityService>();
		// One sweep of the whole tree on an interval tells which sessions Claude Code can still resume; the state builder reads it, the publisher announces flips.
		services.AddSingleton<ISessionResumabilityCache, SessionResumabilityCache>();
		services.AddTransient<ISessionStateBuilder, SessionStateBuilder>();
		services.AddTransient<IRemoteTreeReader, RemoteTreeReader>();
		services.AddTransient<IRemoteRpcModule, TreeRemoteRpcModule>();
		services.AddTransient<IRemoteRpcModule, RecentRemoteRpcModule>();
		services.AddTransient<IRemoteRpcModule, TagsRemoteRpcModule>();
		services.AddSingleton<IRemoteNotificationPublisher, RemoteNotificationPublisher>();

		// Web relay link. Singletons: the connector owns the connect loop, its status and its bus subscription;
		// the config store and HTTP factory are stateless but shared with the relay settings module.
		services.AddSingleton<IRelayConfigStore, RelayConfigStore>();
		services.AddSingleton<IRelayHttpClientFactory, RelayHttpClientFactory>();
		services.AddSingleton<IRelayConnectorService, RelayConnectorService>();
		// The connector hands its live connection to the gateway; attachment.fetch downloads through it (no dependency cycle with the dispatcher).
		services.AddSingleton<RelayBlobGateway>();
		services.AddSingleton<IRelayBlobClient>(sp => sp.GetRequiredService<RelayBlobGateway>());

		// Remote session, attention, catalog and usage methods (web client). Singletons only where state must be shared: the
		// Default profile label (its cached resolution), the parsed-entry cache, the pending-send counters and the per-profile
		// usage cache with its desktop-poller subscription. The fetcher owns one HttpClient. Everything else is stateless.
		services.AddSingleton<IProfileLabelService, ProfileLabelService>();
		services.AddSingleton<ISessionContentStore, SessionContentStore>();
		services.AddSingleton<ISessionEntryReader, SessionEntryReader>();
		services.AddSingleton<ISessionSendService, SessionSendService>();
		// P1.I: the interactive turn stream. The publisher and the send service hold per-turn / per-node state, so they are singletons.
		services.AddSingleton<ITurnProgressSink, TurnEventPublisher>();
		services.AddSingleton<ITurnSendService, TurnSendService>();
		// FR.12.35: the session's model and effort (stateless): every turn path, compaction, lastUsed, the caller's tier, sticky picks.
		services.AddTransient<ISessionModelSettings, SessionModelSettings>();
		services.AddTransient<ITurnSettingsResolver, TurnSettingsResolver>();
		services.AddTransient<IRemoteRpcModule, TurnRpcModule>();
		services.AddTransient<IRemoteRpcModule, SessionQueueRpcModule>();
		// Package J2: the per-session auth error (singleton: the engine writes it, the state builder and the publisher read it), drafts, autocomplete.
		services.AddSingleton<ISessionAuthErrorTracker, SessionAuthErrorTracker>();
		services.AddTransient<IRemoteRpcModule, DraftRpcModule>();
		services.AddTransient<IRemoteRpcModule, AutocompleteRpcModule>();
		services.AddSingleton<IClaudeUsageFetcher, ClaudeUsageFetcher>();
		services.AddSingleton<IRemoteUsageService>(sp => new RemoteUsageService(
			sp.GetRequiredService<IClaudeUsageFetcher>(),
			sp.GetRequiredService<IClaudeUsageService>(),
			sp.GetRequiredService<IClaudeProfileService>(),
			sp.GetRequiredService<IAppSettingsService>(),
			sp.GetRequiredService<IProfileLabelService>(),
			sp.GetRequiredService<IRemoteEventBus>(),
			apiModels: sp.GetRequiredService<TessynDesktop.Services.ApiModels.IApiModelRegistry>(),
			engineSources: sp.GetRequiredService<IEnumerable<IEngineUsageSource>>()));
		services.AddTransient<ITurnOptionsResolver, TurnOptionsResolver>();
		services.AddTransient<IAttentionReplyService, AttentionReplyService>();
		services.AddTransient<IRemoteRpcModule, SessionRpcModule>();
		services.AddTransient<IRemoteRpcModule, AttentionRpcModule>();
		// Focus references (step 1): quote and file resolution at post time, handle-based file reads for clients.
		services.AddSingleton<IFocusRefResolver, FocusRefResolver>();
		services.AddSingleton<IFileAccessService, FileAccessService>();
		services.AddTransient<IRemoteRpcModule, FileRpcModule>();
		// Attachments: per-profile storage, import (loopback), fetch from the web server (relay), list; file.read takes attachment ids.
		services.AddSingleton<IAttachmentService, AttachmentService>();
		services.AddTransient<IRemoteRpcModule, AttachmentRpcModule>();
		services.AddTransient<IRemoteRpcModule, CatalogRpcModule>();
		services.AddTransient<IRemoteRpcModule, UsageRpcModule>();
		// P1.J1: tree and node mutation, session options, local tools (loopback only). The git-origin cache is a singleton: it owns the cached origins.
		services.AddSingleton<IDirectoryGitOrigins, DirectoryGitOrigins>();
		services.AddTransient<ITreeMutationService, TreeMutationService>();
		services.AddTransient<ISessionOptionsService, SessionOptionsService>();
		services.AddTransient<ILocalToolsService, LocalToolsService>();
		services.AddTransient<IRemoteRpcModule, TreeMutationRpcModule>();
		services.AddTransient<IRemoteRpcModule, SessionOptionsRpcModule>();
		services.AddTransient<IRemoteRpcModule, LocalToolsRpcModule>();
	}
}
