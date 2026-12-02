using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace TessynDesktop.WPF.Switch;

/// <summary>What the start-up update check decided.</summary>
/// <remarks>Created by Claude</remarks>
public enum SelfUpdateOutcome
{
	/// <summary>Not looked at: a test or custom environment, or the restarted process.</summary>
	Disabled,

	/// <summary>This process runs from a build output folder; it never updates itself there (rule A15).</summary>
	RunningFromBuildOutput,

	/// <summary>No source location is configured, or it holds no WPF build.</summary>
	NoBuild,

	/// <summary>The run folder already has the newest build.</summary>
	UpToDate,

	/// <summary>A newer build exists: a script was started that waits for this process to exit, copies the build and starts the client again. The caller must exit now.</summary>
	RestartScheduled,

	/// <summary>A newer build exists, but the script could not be started; the client carries on with the old build.</summary>
	ScriptFailed,

	/// <summary>(Exit check) Nothing newer to copy: neither the client nor a host that is not running.</summary>
	NothingToCopy,

	/// <summary>(Exit check) A script was started that waits for this process to exit and copies the newer build (and the host's, when it is not running) without starting anything.</summary>
	CopyScheduledOnExit,
}

/// <summary>Starts the updater script (a seam for tests).</summary>
/// <remarks>Created by Claude</remarks>
public interface IUpdateScriptLauncher
{
	void Start(string scriptPath);
}

/// <summary>Runs the script with Windows PowerShell, hidden.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class PowerShellScriptLauncher : IUpdateScriptLauncher
{
	public void Start(string scriptPath) => Process.Start(CreateStartInfo(scriptPath))?.Dispose();

	/// <summary>
	/// No shell start and no console window: under Windows Terminal as the default terminal a shell start shows a console window whatever <c>-WindowStyle</c> says.
	/// The scripts need no output or input; their result goes to the result file.
	/// </summary>
	public static ProcessStartInfo CreateStartInfo(string scriptPath) => new()
	{
		FileName = "powershell.exe",
		Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
		UseShellExecute = false,
		CreateNoWindow = true,
	};
}

/// <summary>
/// The WPF self-update (decision A23 Q7, work package W13). The client runs from its own folder (<c>[Publish-WPF]</c>), never from the build output (rule A15), so a build never
/// meets a locked file. At start it compares its assembly with the newest build under <c>SourceCodesLocation</c>; when that is newer it starts a hidden script that waits for this
/// process to exit, copies the build over the run folder (the <c>host</c> sub folder is not touched) with retries, and starts the client again with <c>--no-self-update</c>, so a copy
/// that keeps failing cannot restart it forever. The copy keeps write times, so the restarted client finds itself up to date.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class WpfSelfUpdater
{
	private readonly string _runFolder;
	private readonly string? _sourceLocation;
	private readonly IUpdateScriptLauncher _launcher;
	private readonly string _scriptDirectory;
	private readonly ILogger _logger;
	private readonly IHostPresence _hostPresence;

	/// <param name="hostPresence">Tells whether a daemon host runs (its folder is then not refreshed at exit); null = no host is assumed to run.</param>
	public WpfSelfUpdater(string runFolder, string? sourceLocation, IUpdateScriptLauncher launcher, string scriptDirectory, ILogger logger, IHostPresence? hostPresence = null)
	{
		_hostPresence = hostPresence ?? new NoHostPresence();
		_runFolder = runFolder.TrimEnd('\\', '/');
		_sourceLocation = sourceLocation;
		_launcher = launcher;
		_scriptDirectory = scriptDirectory;
		_logger = logger;
	}

	/// <summary>Checks for a newer build and, when there is one, schedules the copy and restart. Never throws.</summary>
	/// <param name="processId">This process; the script waits for it to exit.</param>
	/// <param name="restartArguments">The arguments to start the client with again (<c>--no-self-update</c> is added).</param>
	public SelfUpdateOutcome CheckAndScheduleRestart(int processId, IReadOnlyList<string> restartArguments)
	{
		try
		{
			ReportPreviousUpdate();
			if (SourceBuilds.IsBuildOutput(_runFolder))
			{
				_logger.LogWarning("Self-update: running from a build output ({Folder}); it is disabled. Start the client from {RunFolder}", _runFolder, Constants.Switch.RunFolderName);
				return SelfUpdateOutcome.RunningFromBuildOutput;
			}

			if (string.IsNullOrWhiteSpace(_sourceLocation))
			{
				_logger.LogInformation("Self-update: no source location configured (SourceCodesLocation in appsettings.json); skipped");
				return SelfUpdateOutcome.NoBuild;
			}

			var buildDir = SourceBuilds.FindNewestBuild(_sourceLocation, Constants.Switch.WpfProjectFolder, Constants.Switch.WpfAssemblyName);
			if (buildDir == null)
			{
				_logger.LogInformation("Self-update: no WPF build found under {Source}", _sourceLocation);
				return SelfUpdateOutcome.NoBuild;
			}

			if (!NeedsUpdate(buildDir, _runFolder))
			{
				_logger.LogInformation("Self-update: the run folder is current");
				return SelfUpdateOutcome.UpToDate;
			}

			_logger.LogInformation("Self-update: a newer build exists in {Build}; restarting after the copy", buildDir);
			var arguments = new List<string> { Constants.Switch.NoSelfUpdateArgument };
			arguments.AddRange(restartArguments.Where(a => !string.Equals(a, Constants.Switch.NoSelfUpdateArgument, StringComparison.OrdinalIgnoreCase)));
			var scriptPath = Path.Combine(_scriptDirectory, string.Format(Constants.Switch.UpdateScriptFileFormat, processId));
			File.WriteAllText(scriptPath, BuildScript(buildDir, _runFolder, Path.Combine(_runFolder, Constants.Switch.WpfExeName), arguments, processId, ResultPath), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
			_launcher.Start(scriptPath);
			return SelfUpdateOutcome.RestartScheduled;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Self-update failed; carrying on with the current build");
			return SelfUpdateOutcome.ScriptFailed;
		}
	}

	private sealed class NoHostPresence : IHostPresence
	{
		public bool IsHostRunning() => false;
	}

	/// <summary>
	/// The newest WPF build folder when it holds something this run folder does not (the same test as the start-up check, <see cref="NeedsUpdate"/>); null when there is no source
	/// location, no build, the run folder is current, or this process runs from a build output (never updated, rule A15). Cheap: file stats only, no copying. Never throws.
	/// </summary>
	public string? FindPendingClientBuild()
	{
		try
		{
			if (SourceBuilds.IsBuildOutput(_runFolder) || string.IsNullOrWhiteSpace(_sourceLocation))
				return null;

			var buildDir = SourceBuilds.FindNewestBuild(_sourceLocation, Constants.Switch.WpfProjectFolder, Constants.Switch.WpfAssemblyName);
			return buildDir != null && NeedsUpdate(buildDir, _runFolder) ? buildDir : null;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogDebug(ex, "Self-update: the check for a newer build failed");
			return null;
		}
	}

	/// <summary>The newest Avalonia (host) build folder when the <c>host</c> folder lacks something of it and no host runs; null otherwise. A running host is never refreshed (its files are locked); the stale-daemon banner covers that case.</summary>
	public string? FindPendingHostBuild()
	{
		try
		{
			if (SourceBuilds.IsBuildOutput(_runFolder) || string.IsNullOrWhiteSpace(_sourceLocation))
				return null;

			var buildDir = SourceBuilds.FindNewestBuild(_sourceLocation, Constants.Switch.HostProjectFolder, Constants.Switch.HostAssemblyName);
			if (buildDir == null)
				return null;

			var hostFolder = Path.Combine(_runFolder, Constants.Switch.HostFolderName);
			if (Directory.Exists(hostFolder) && !NeedsUpdate(buildDir, hostFolder))
				return null;

			return _hostPresence.IsHostRunning() ? null : buildDir;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogDebug(ex, "Self-update: the check for a newer host build failed");
			return null;
		}
	}

	/// <summary>
	/// The exit check: when a newer client build (or a newer host build, with no host running) exists, starts a hidden script that waits for this process to exit and copies it, and starts
	/// nothing (the user is closing). Never throws.
	/// </summary>
	public SelfUpdateOutcome ScheduleCopyOnExit(int processId)
	{
		try
		{
			var copies = new List<(string Source, string Destination)>();
			var clientBuild = FindPendingClientBuild();
			if (clientBuild != null)
				copies.Add((clientBuild, _runFolder));

			var hostBuild = FindPendingHostBuild();
			if (hostBuild != null)
				copies.Add((hostBuild, Path.Combine(_runFolder, Constants.Switch.HostFolderName)));

			if (copies.Count == 0)
				return SelfUpdateOutcome.NothingToCopy;

			_logger.LogInformation("Self-update: copying {Count} newer build(s) after exit: {Builds}", copies.Count, string.Join(", ", copies.Select(c => c.Source)));
			var scriptPath = Path.Combine(_scriptDirectory, string.Format(Constants.Switch.ExitUpdateScriptFileFormat, processId));
			File.WriteAllText(scriptPath, BuildExitScript(copies, processId, ResultPath), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
			_launcher.Start(scriptPath);
			return SelfUpdateOutcome.CopyScheduledOnExit;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Self-update on exit failed");
			return SelfUpdateOutcome.ScriptFailed;
		}
	}

	/// <summary>True when a daemon host runs (FR.35: its folder is then left out of the copy of a release, its files are locked).</summary>
	public bool IsHostRunning() => _hostPresence.IsHostRunning();

	/// <summary>
	/// FR.35 "Restart now": starts the script that waits for this process, copies the staged release over the run folder (<c>host\</c> only when <paramref name="includeHost"/>;
	/// nothing is deleted) and starts the client again with <c>--no-self-update</c>. The timestamp test of the source-tree update does not apply: a release is newer by its version.
	/// </summary>
	public SelfUpdateOutcome ScheduleReleaseRestart(string stagingDir, bool includeHost, int processId, IReadOnlyList<string> restartArguments)
	{
		try
		{
			var arguments = new List<string> { Constants.Switch.NoSelfUpdateArgument };
			arguments.AddRange(restartArguments.Where(a => !string.Equals(a, Constants.Switch.NoSelfUpdateArgument, StringComparison.OrdinalIgnoreCase)));
			var scriptPath = Path.Combine(_scriptDirectory, string.Format(Constants.Switch.UpdateScriptFileFormat, processId));
			File.WriteAllText(scriptPath, BuildScript(stagingDir, _runFolder, Path.Combine(_runFolder, Constants.Switch.WpfExeName), arguments, processId, ResultPath, excludeDirectories: ReleaseExclusions(stagingDir, includeHost)), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
			_launcher.Start(scriptPath);
			_logger.LogInformation("Release install: copying {Staging} after exit, then restarting (host included: {HostIncluded})", stagingDir, includeHost);
			return SelfUpdateOutcome.RestartScheduled;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
		{
			_logger.LogError(ex, "The release install script could not be started");
			return SelfUpdateOutcome.ScriptFailed;
		}
	}

	/// <summary>FR.35 install on exit: the same copy as <see cref="ScheduleReleaseRestart"/>, but nothing is started afterwards (the user is closing).</summary>
	public SelfUpdateOutcome ScheduleReleaseCopyOnExit(string stagingDir, bool includeHost, int processId)
	{
		try
		{
			var scriptPath = Path.Combine(_scriptDirectory, string.Format(Constants.Switch.ExitUpdateScriptFileFormat, processId));
			File.WriteAllText(scriptPath, BuildExitScript([(stagingDir, _runFolder)], processId, ResultPath, excludeDirectories: ReleaseExclusions(stagingDir, includeHost)), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
			_launcher.Start(scriptPath);
			_logger.LogInformation("Release install: copying {Staging} after exit (host included: {HostIncluded})", stagingDir, includeHost);
			return SelfUpdateOutcome.CopyScheduledOnExit;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
		{
			_logger.LogError(ex, "The release install script on exit could not be started");
			return SelfUpdateOutcome.ScriptFailed;
		}
	}

	/// <summary>The staged <c>host</c> folder is left out of the copy while a host runs.</summary>
	private static IReadOnlyList<string>? ReleaseExclusions(string stagingDir, bool includeHost) =>
		includeHost ? null : [Path.Combine(stagingDir, Constants.Switch.HostFolderName)];

	/// <summary>
	/// The exit script: wait for the process, then copy each (source, destination) pair with retries (robocopy, nothing deleted) and record the worst result; nothing is started.
	/// Paths are literal PowerShell strings, so a run folder named <c>[Publish-WPF]</c> is no wildcard problem.
	/// </summary>
	public static string BuildExitScript(IReadOnlyList<(string Source, string Destination)> copies, int processId, string resultPath, IReadOnlyList<int>? retryDelays = null, IReadOnlyList<string>? excludeDirectories = null)
	{
		var delays = string.Join(", ", retryDelays ?? Constants.Switch.ScriptRetryDelaysSeconds);
		var exclude = ExcludeArguments(excludeDirectories);
		var calls = string.Join("\n", copies.Select(c => $"$code = Copy-Build {Quote(c.Source)} {Quote(c.Destination)}\nif ($code -gt $worst) {{ $worst = $code }}"));
		return
$@"$result = {Quote(resultPath)}
$delays = @({delays})
function Copy-Build($source, $dest) {{
    $code = 16
    foreach ($delay in $delays) {{
        robocopy $source $dest /E {exclude}/R:2 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
        $code = $LASTEXITCODE
        if ($code -lt 8) {{ break }}
        Start-Sleep -Seconds $delay
    }}
    return $code
}}
try {{ Wait-Process -Id {processId} -Timeout {Constants.Switch.ScriptWaitForExitSeconds} -ErrorAction SilentlyContinue }} catch {{ }}
$worst = 0
{calls}
try {{
    if ($worst -lt 8) {{ Set-Content -LiteralPath $result -Value 'ok' }} else {{ Set-Content -LiteralPath $result -Value ('failed: robocopy exit code ' + $worst) }}
}} catch {{ }}
";
	}
	/// <summary>Where the script records how the copy ended ("ok" or "failed ..."); the next start reads and deletes it.</summary>
	public string ResultPath => Path.Combine(_scriptDirectory, Constants.Switch.UpdateResultFileName);

	/// <summary>
	/// True when the build folder holds something the run folder does not: a file the run folder lacks, or a newest write time (over all files, not only the main assembly) that is later.
	/// The run folder's own <c>host</c> sub folder is ignored. A copy that stopped half way is thereby noticed at the next start.
	/// </summary>
	public static bool NeedsUpdate(string buildDir, string runFolder)
	{
		var buildNewest = DateTime.MinValue;
		foreach (var file in Directory.EnumerateFiles(buildDir, "*", SearchOption.AllDirectories))
		{
			buildNewest = Max(buildNewest, File.GetLastWriteTimeUtc(file));
			if (!File.Exists(Path.Combine(runFolder, Path.GetRelativePath(buildDir, file))))
				return true;
		}

		var runNewest = DateTime.MinValue;
		var hostFolder = Path.Combine(runFolder, Constants.Switch.HostFolderName) + Path.DirectorySeparatorChar;
		foreach (var file in Directory.EnumerateFiles(runFolder, "*", SearchOption.AllDirectories))
		{
			if (!file.StartsWith(hostFolder, StringComparison.OrdinalIgnoreCase))
				runNewest = Max(runNewest, File.GetLastWriteTimeUtc(file));
		}

		return buildNewest > runNewest;
	}

	private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

	/// <summary>Logs a warning when the previous update's script reported a failed copy (a mixed-version run folder), then forgets it.</summary>
	private void ReportPreviousUpdate()
	{
		try
		{
			if (!File.Exists(ResultPath))
				return;

			var text = File.ReadAllText(ResultPath).Trim();
			File.Delete(ResultPath);
			if (text.StartsWith("failed", StringComparison.OrdinalIgnoreCase))
				_logger.LogWarning("The previous self-update did not finish copying ({Result}); the run folder may hold files of two builds. It will be tried again at the next start", text);
		}
		catch (IOException)
		{
		}
	}

	/// <summary>
	/// The script text: wait for the process, copy with retries (robocopy, nothing deleted), write the result, start the client again. The client is started with
	/// <c>Process.Start</c>: <c>Start-Process</c> takes its path as a wildcard pattern, and <c>[Publish-WPF]</c> is an invalid one.
	/// </summary>
	public static string BuildScript(string sourceDir, string destinationDir, string exePath, IReadOnlyList<string> arguments, int processId, string resultPath, IReadOnlyList<int>? retryDelays = null, IReadOnlyList<string>? excludeDirectories = null)
	{
		var delays = string.Join(", ", retryDelays ?? Constants.Switch.ScriptRetryDelaysSeconds);
		var exclude = ExcludeArguments(excludeDirectories);
		return
$@"$source = {Quote(sourceDir)}
$dest = {Quote(destinationDir)}
$result = {Quote(resultPath)}
$delays = @({delays})
try {{ Wait-Process -Id {processId} -Timeout {Constants.Switch.ScriptWaitForExitSeconds} -ErrorAction SilentlyContinue }} catch {{ }}
$code = 16
foreach ($delay in $delays) {{
    robocopy $source $dest /E {exclude}/R:2 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
    $code = $LASTEXITCODE
    if ($code -lt 8) {{ break }}
    Start-Sleep -Seconds $delay
}}
try {{
    if ($code -lt 8) {{ Set-Content -LiteralPath $result -Value 'ok' }} else {{ Set-Content -LiteralPath $result -Value ('failed: robocopy exit code ' + $code) }}
}} catch {{ }}
{StartClientSnippet(exePath, arguments, "$dest")}";
	}

	/// <summary>A script that only waits for this process to exit and starts the client again (the daemon was restarted underneath it).</summary>
	public static string BuildRestartScript(string exePath, IReadOnlyList<string> arguments, int processId, string workingDirectory) =>
$@"try {{ Wait-Process -Id {processId} -Timeout {Constants.Switch.ScriptWaitForExitSeconds} -ErrorAction SilentlyContinue }} catch {{ }}
{StartClientSnippet(exePath, arguments, Quote(workingDirectory))}";

	private static string StartClientSnippet(string exePath, IReadOnlyList<string> arguments, string workingDirectoryExpression) =>
$@"$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = {Quote(exePath)}
$psi.Arguments = {Quote(string.Join(' ', arguments.Select(WindowsArgument)))}
$psi.WorkingDirectory = {workingDirectoryExpression}
$psi.UseShellExecute = $false
[System.Diagnostics.Process]::Start($psi) | Out-Null
";

	/// <summary>The robocopy switch that leaves folders out of a copy (<c>/XD 'a' 'b' </c>, with its trailing space); empty without any, so the script text of the source-tree update is unchanged.</summary>
	private static string ExcludeArguments(IReadOnlyList<string>? directories) =>
		directories is { Count: > 0 } ? "/XD " + string.Join(' ', directories.Select(Quote)) + " " : string.Empty;

	private static string Quote(string value) => "'" + value.Replace("'", "''") + "'";

	private static string WindowsArgument(string argument) =>
		argument.Length > 0 && argument.IndexOfAny([' ', '\t', '"']) < 0 ? argument : "\"" + argument.Replace("\"", "\\\"") + "\"";
}
