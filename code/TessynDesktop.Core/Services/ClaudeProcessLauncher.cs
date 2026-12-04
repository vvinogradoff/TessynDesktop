using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Serilog;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Services;

/// <summary>
/// Builds the <see cref="ProcessStartInfo"/> and spawns a claude CLI process, including the
/// Windows .cmd-file retry-via-cmd.exe fallback and the profile/Ollama/proxy environment-variable
/// setup. Shared between <see cref="ClaudeProcessManager"/> (One-shot Mode, one process per turn)
/// and the Streaming Session Mode process manager (FR.19, one persistent process across turns) —
/// spawning is identical between the two; only what happens to stdin/stdout afterward differs.
/// Extracted from <c>ClaudeProcessManager.TryStartProcess</c> (Stage 2 of FR.19).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ClaudeProcessLauncher
{
	private static readonly ILogger _log = Log.ForContext<ClaudeProcessLauncher>();

	// Encoding.UTF8 writes a byte-order-mark preamble on the first write to a redirected stream.
	// One-shot Mode's --input-format text tolerates this on stdin; a stream-json turn does not —
	// the CLI's strict per-line JSON parser rejects a leading BOM with "Unrecognized token" (found
	// while verifying Streaming Session Mode, FR.19, against the real CLI). Use the BOM-less
	// variant for all three redirected streams so neither mode is affected by it.
	private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

	private readonly IAppSettingsService _appSettings;

	// ISSUE.010: keys the per-CLAUDE_CONFIG_DIR spawn lock below. All "Default profile" spawns
	// (profileConfigDir null/empty — no CLAUDE_CONFIG_DIR override) share one key since they all
	// hit the same literal ~/.claude credential store regardless of caller.
	private const string DefaultProfileLockKey = "(default-profile)";
	private readonly ConcurrentDictionary<string, object> _spawnLocks = new(StringComparer.OrdinalIgnoreCase);

	private readonly IApiGatewayTokenRegistry? _tokens;
	private readonly Lazy<IAgentMcpServer>? _listener;

	/// <param name="appSettings">The proxy setting.</param>
	/// <param name="tokens">Mints the gateway token of an API turn (FR.34.14). Without it an API route cannot start.</param>
	/// <param name="listener">The loopback listener whose live port the API route's base URL names (read lazily: it depends on the turn service).</param>
	public ClaudeProcessLauncher(
		IAppSettingsService appSettings,
		IApiGatewayTokenRegistry? tokens = null,
		Lazy<IAgentMcpServer>? listener = null)
	{
		_appSettings = appSettings;
		_tokens      = tokens;
		_listener    = listener;
	}

	/// <summary>
	/// Starts a claude process with the given arguments. On Windows, retries via <c>cmd.exe /c</c>
	/// if the direct spawn fails — 'claude' is often a .cmd file which requires cmd.exe to launch
	/// when UseShellExecute=false.
	/// </summary>
	/// <remarks>
	/// ISSUE.010: the spawn itself is serialized per <paramref name="profileConfigDir"/> — the CLI
	/// checks/refreshes its OAuth token at startup, and two processes launched at the same instant
	/// against the same <c>CLAUDE_CONFIG_DIR</c> can race a refresh-token rotation, leaving whichever
	/// loses unable to authenticate ("OAuth session expired and could not be refreshed") even though
	/// the account itself is fine. The lock is held only around the launch call, not the process's
	/// subsequent lifetime, so turns sharing a profile still run fully in parallel once started.
	/// </remarks>
	public Process? Start(
		string claudePath,
		string arguments,
		string workingDirectory,
		string? profileConfigDir = null,
		ModelRoute? route = null,
		string? nodeId = null)
	{
		route ??= ModelRoute.Anthropic;
		var spawnLock = _spawnLocks.GetOrAdd(
			string.IsNullOrEmpty(profileConfigDir) ? DefaultProfileLockKey : profileConfigDir,
			_ => new object());

		lock (spawnLock)
		{
			var process = TryStartProcess(claudePath, arguments, workingDirectory, profileConfigDir, route, nodeId);

			if (process == null && OperatingSystem.IsWindows())
			{
				var cmdArgs = $"/c \"{claudePath}\" {arguments}";
				_log.Debug("Direct spawn failed — retrying via cmd.exe /c. Args={CmdArgs}", cmdArgs);
				process = TryStartProcess("cmd.exe", cmdArgs, workingDirectory, profileConfigDir, route, nodeId);
			}

			return process;
		}
	}

	/// <summary>FR.36.1: the pid and the start time identify the claude process for the orphan check after a crash.</summary>
	private static void ReportToJournal(Process process)
	{
		try
		{
			TurnJournalScope.Current?.AddProcess(process.Id, process.StartTime.ToUniversalTime(), ProcessKind.ClaudeCli);
		}
		catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
		{
			// A process that already exited has no start time to read; there is no orphan to look for then.
		}
	}

	private void Revoke(string? gatewayToken)
	{
		if (gatewayToken != null)
			_tokens?.Revoke(gatewayToken);
	}

	private Process? TryStartProcess(
		string fileName,
		string arguments,
		string workingDirectory,
		string? profileConfigDir,
		ModelRoute route,
		string? nodeId)
	{
		var psi = new ProcessStartInfo(fileName, arguments)
		{
			WorkingDirectory       = workingDirectory,
			RedirectStandardInput  = true,
			RedirectStandardOutput = true,
			RedirectStandardError  = true,
			UseShellExecute        = false,
			CreateNoWindow         = true,
			StandardInputEncoding  = Utf8NoBom,
			StandardOutputEncoding = Utf8NoBom,
			StandardErrorEncoding  = Utf8NoBom,
		};

		// Route-specific environment (FR.34.11, FR.34.12, FR.12.14); a provider key is never part of it.
		var httpsProxy = route.IsApi || route.Kind == ModelRouteKind.Anthropic ? _appSettings.Settings.HttpsProxy : null;
		string? gatewayToken = null;
		var gatewayPort = 0;
		if (route.IsApi)
		{
			// The port is read now: the listener may have restarted on another one since the route was resolved. The token is minted
			// right before the process starts and revoked when it exits (or when it does not start at all).
			gatewayPort = _listener?.Value.Port ?? 0;
			if (gatewayPort <= 0 || _tokens == null || string.IsNullOrEmpty(nodeId))
				throw new InvalidOperationException(Constants.ApiModels.ListenerDownMessage);
			gatewayToken = _tokens.Mint(nodeId, route.Api!.Id);
		}

		ClaudeProcessEnvironment.Apply(psi.Environment, route, profileConfigDir, httpsProxy, gatewayPort, gatewayToken);
		if (!string.IsNullOrWhiteSpace(httpsProxy) && route.Kind != ModelRouteKind.Ollama)
			_log.Information("HTTPS proxy configured: {Proxy}", httpsProxy);

		try
		{
			var process = Process.Start(psi);
			if (process == null)
			{
				Revoke(gatewayToken);
				return null;
			}

			ReportToJournal(process);

			if (gatewayToken != null)
			{
				// The token dies with the process. Subscribing after a very fast exit still raises the event.
				process.EnableRaisingEvents = true;
				process.Exited += (_, _) => Revoke(gatewayToken);
			}

			return process;
		}
		catch (Win32Exception ex)
		{
			_log.Warning("Win32Exception starting {FileName}: {Message}", fileName, ex.Message);
			Revoke(gatewayToken);
			return null;
		}
		catch
		{
			Revoke(gatewayToken);
			throw;
		}
	}
}
