using Microsoft.Extensions.Logging;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Switch;

/// <summary>
/// The update source "GitHub releases" (FR.35), for an install without a source tree. At start and then every 6 hours it asks GitHub for the latest release and, when that is newer than
/// this client's own version, shows "A new release is available" with <i>Download and Install</i>. The link stages the release off the UI thread (download, SHA-256, unpack) and the notice
/// becomes the ready state of FR.32.3 with <i>Restart now</i>; closing the client installs the staged release as well. The pending-release marker keeps the staging folder until a copy
/// succeeded. Created only in the real environment from the run folder, and never beside the source-tree source.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ReleaseUpdateService : ILiveUpdate
{
	private readonly GitHubReleaseChecker _checker;
	private readonly ReleaseStager _stager;
	private readonly PendingReleaseStore _store;
	private readonly WpfSelfUpdater _updater;
	private readonly UpdateNoticeViewModel _notice;
	private readonly IUiDispatcher _ui;
	private readonly IReadOnlyList<string> _arguments;
	private readonly Action _shutdown;
	private readonly TimeSpan _interval;
	private readonly int _processId;
	private readonly Version _current;
	private readonly ILogger _logger;
	private readonly CancellationTokenSource _stop = new();
	private ReleaseInfo? _available;
	private PendingRelease? _ready;
	private int _downloading;
	private int _restarting;

	/// <param name="current">This client's own version (injected so tests need no assembly).</param>
	public ReleaseUpdateService(GitHubReleaseChecker checker, ReleaseStager stager, PendingReleaseStore store, WpfSelfUpdater updater, UpdateNoticeViewModel notice, IUiDispatcher ui,
		IReadOnlyList<string> arguments, Action shutdown, TimeSpan interval, int processId, Version current, ILogger logger)
	{
		_checker = checker;
		_stager = stager;
		_store = store;
		_updater = updater;
		_notice = notice;
		_ui = ui;
		_arguments = arguments;
		_shutdown = shutdown;
		_interval = interval;
		_processId = processId;
		_current = AppVersion.Normalize(current);
		_logger = logger;
		_notice.RestartHandler = RestartNow;
		_notice.DownloadHandler = () => _ = Task.Run(() => DownloadAsync(_stop.Token));
	}

	public event Action? Checked;

	/// <summary>Settles the marker of an earlier install, then looks for a release now and every interval, on the thread pool.</summary>
	public void Start() => _ = Task.Run(() => LoopAsync(_stop.Token));

	/// <summary>True while a staged release waits for "Restart now" or the close of the client.</summary>
	public bool IsReady => _ready != null;

	/// <summary>
	/// Reads the marker an earlier run left (the result of its copy script, the client's own version): an installed release is forgotten and its staging deleted (when the host was
	/// copied too, otherwise the host folder is refreshed at the next host start); a failed or never-run install keeps the staging and offers <i>Restart now</i> again.
	/// </summary>
	public void Reconcile()
	{
		var marker = _store.Read();
		if (marker == null)
			return;

		var version = AppVersion.Parse(marker.Version);
		var installed = version != null && _current >= version;
		if (marker.State == PendingReleaseState.HostPending)
		{
			if (!installed || !Directory.Exists(Path.Combine(marker.Staging, Constants.Switch.HostFolderName)))
				_store.Clear(marker, deleteVersionFolder: true);

			return;
		}

		if (marker.State == PendingReleaseState.Installing)
		{
			var failed = ReadScriptFailure();
			if (!failed && installed)
			{
				if (marker.HostIncluded)
				{
					_logger.LogInformation("Release {Version} is installed; its staging folder is deleted", marker.Version);
					_store.Clear(marker, deleteVersionFolder: true);
				}
				else
				{
					_logger.LogInformation("Release {Version} is installed except for the host folder (the host ran); the next host start refreshes it", marker.Version);
					_store.Write(marker with { State = PendingReleaseState.HostPending });
				}

				return;
			}

			_logger.LogWarning("The install of release {Version} did not finish ({Why}); the staged files are kept and can be installed again", marker.Version, failed ? "the copy failed" : "the client is still the old one");
			marker = marker with { State = PendingReleaseState.Staged };
			_store.Write(marker);
		}

		if (installed || version == null || !ReleaseStager.IsComplete(marker.Staging))
		{
			_store.Clear(marker, deleteVersionFolder: true);
			return;
		}

		_ready = marker;
		_ui.Post(() => _notice.Show(UpdateNoticeState.Ready, marker.Version));
	}

	/// <summary>One look at GitHub: shows the notice for a newer release, hides it for none. Silent on errors. Does nothing while a download runs or a staged release waits.</summary>
	public async Task CheckNowAsync(CancellationToken cancellationToken)
	{
		if (_ready == null && Volatile.Read(ref _downloading) == 0)
		{
			var result = await _checker.CheckAsync(cancellationToken);
			if (result.Release != null)
			{
				if (AppVersion.Normalize(result.Release.Version) > _current)
				{
					_available = result.Release;
					var version = result.Release.Version.ToString();
					_ui.Post(() =>
					{
						if (_notice.State != UpdateNoticeState.Downloading)
							_notice.Show(UpdateNoticeState.ReleaseAvailable, version);
					});
				}
				else
				{
					_available = null;
					_ui.Post(() =>
					{
						if (_notice.State == UpdateNoticeState.ReleaseAvailable)
							_notice.Hide();
					});
				}
			}
		}

		Checked?.Invoke();
	}

	/// <summary>"Download and Install" and "Retry": stages the release (download, checksum, unpack) and, when that worked, shows the ready notice. A failure shows the reason with "Retry".</summary>
	public async Task DownloadAsync(CancellationToken cancellationToken)
	{
		var release = _available;
		if (release == null || Interlocked.Exchange(ref _downloading, 1) == 1)
			return;

		var version = release.Version.ToString();
		try
		{
			_ui.Post(() => _notice.Show(UpdateNoticeState.Downloading, version));
			var result = await _stager.StageAsync(release, cancellationToken);
			if (result.Succeeded)
			{
				_ready = _store.Read();
				_ui.Post(() => _notice.Show(UpdateNoticeState.Ready, version));
			}
			else
				_ui.Post(() => _notice.Show(UpdateNoticeState.DownloadFailed, version, result.Reason ?? string.Empty));
		}
		catch (OperationCanceledException)
		{
		}
		finally
		{
			Volatile.Write(ref _downloading, 0);
		}
	}

	/// <summary>"Restart now": copies the staged release and starts the client again, then shuts this process down.</summary>
	public void RestartNow()
	{
		var ready = _ready;
		if (ready == null)
			return;

		var includeHost = !_updater.IsHostRunning();
		_store.Write(ready with { State = PendingReleaseState.Installing, HostIncluded = includeHost });
		if (_updater.ScheduleReleaseRestart(ready.Staging, includeHost, _processId, _arguments) == SelfUpdateOutcome.RestartScheduled)
		{
			MarkRestarting();
			_shutdown();
			return;
		}

		_store.Write(ready);
	}

	public void MarkRestarting() => Interlocked.Exchange(ref _restarting, 1);

	/// <summary>On exit: copies a staged release (the host's folder too only when no host runs) without starting anything.</summary>
	public SelfUpdateOutcome OnExit()
	{
		_stop.Cancel();
		if (Volatile.Read(ref _restarting) == 1)
			return SelfUpdateOutcome.Disabled;

		var ready = _ready;
		if (ready == null)
			return SelfUpdateOutcome.NothingToCopy;

		var includeHost = !_updater.IsHostRunning();
		_store.Write(ready with { State = PendingReleaseState.Installing, HostIncluded = includeHost });
		var outcome = _updater.ScheduleReleaseCopyOnExit(ready.Staging, includeHost, _processId);
		if (outcome != SelfUpdateOutcome.CopyScheduledOnExit)
			_store.Write(ready);

		return outcome;
	}

	private async Task LoopAsync(CancellationToken cancellationToken)
	{
		try
		{
			Reconcile();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogWarning(ex, "The pending release could not be settled");
		}

		using var timer = new PeriodicTimer(_interval);
		try
		{
			do
			{
				try
				{
					await CheckNowAsync(cancellationToken);
				}
				catch (Exception ex) when (ex is not OperationCanceledException)
				{
					_logger.LogDebug(ex, "The release check failed");
				}
			}
			while (await timer.WaitForNextTickAsync(cancellationToken));
		}
		catch (OperationCanceledException)
		{
		}
	}

	/// <summary>True when the copy script recorded a failure; the result file is read once and deleted (it belongs to this source).</summary>
	private bool ReadScriptFailure()
	{
		try
		{
			if (!File.Exists(_updater.ResultPath))
				return false;

			var text = File.ReadAllText(_updater.ResultPath).Trim();
			File.Delete(_updater.ResultPath);
			return text.StartsWith("failed", StringComparison.OrdinalIgnoreCase);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	public void Dispose() => _stop.Dispose();
}
