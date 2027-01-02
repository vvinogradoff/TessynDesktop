using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using Serilog;

namespace TessynDesktop.Services;

/// <remarks>Created by Claude</remarks>
public sealed class ClaudeStreamingSessionManager : IClaudeStreamingSessionManager
{
	private static readonly ILogger _log = Log.ForContext<ClaudeStreamingSessionManager>();

	private sealed class Handle
	{
		public required Process Process;
		public required Action<ClaudeStreamEvent> OnEvent;
		/// <summary>The route the process was started with (FR.34.13).</summary>
		public required ModelRoute Route;
		/// <summary>True once a route change replaced this process: its exit is then not reported as the session's (the new one is running).</summary>
		public bool Replaced;
		public readonly object Lock = new();
		public TaskCompletionSource<bool>? PendingTurn;
		/// <summary>Additive, per-turn observer — see <see cref="IClaudeStreamingSessionManager.SendTurnAsync"/>.</summary>
		public Action<ClaudeStreamEvent>? TurnObserver;
		/// <summary>One stdin writer at a time: <see cref="StreamWriter"/> does not allow concurrent writes (FR.12.40).</summary>
		public readonly SemaphoreSlim WriteLock = new(1, 1);
		/// <summary>FR.12.40: the uuids of injected messages the CLI has not echoed yet. Guarded by <see cref="Lock"/>.</summary>
		public readonly List<(string Uuid, InjectionCallbacks? Callbacks)> Injected = [];
		/// <summary>FR.12.40: the last result withheld for them, and the timer that ends the turn with it if the process stays silent. Guarded by <see cref="Lock"/>.</summary>
		public ClaudeStreamEvent? Withheld;
		public CancellationTokenSource? Silence;
		/// <summary>Events reach the callbacks one at a time: from the read loop, or from the silence timer.</summary>
		public readonly object DeliveryLock = new();
		/// <summary>FR.12.40: tokens and cost of the results of this turn that did not end it. Guarded by <see cref="Lock"/>.</summary>
		public int CarriedInputTokens;
		public int CarriedOutputTokens;
		public double CarriedCostUsd;
		/// <summary>
		/// ISSUE.019: the <c>total_cost_usd</c> of the last result this process reported. The CLI's value is the running total of the process, so a
		/// turn costs the difference. A new process (a new handle) starts from 0. Guarded by <see cref="Lock"/>.
		/// </summary>
		public double LastTotalCostUsd;
	}

	private readonly ClaudeProcessLauncher _launcher;
	private readonly ConcurrentDictionary<string, Handle> _handles = new();

	private readonly TimeSpan _unconfirmedTimeout;

	public event Action<string>? ProcessExited;

	public ClaudeStreamingSessionManager(ClaudeProcessLauncher launcher, TimeSpan? unconfirmedTimeout = null)
	{
		_launcher           = launcher;
		_unconfirmedTimeout = unconfirmedTimeout ?? Constants.Turns.UnconfirmedInjectionTimeout;
	}

	public bool EnsureStarted(string nodeId, StreamingSpawnParams spawnParams, Action<ClaudeStreamEvent> onEvent)
	{
		if (_handles.TryGetValue(nodeId, out var existing))
		{
			if (existing.Route.Equals(spawnParams.Route))
			{
				existing.OnEvent = onEvent;
				return false;
			}

			// FR.34.13: the session's route changed, so the process is stopped and started again with the new one (a new gateway
			// token; the old one is revoked when the old process exits). The old handle leaves the table now, so its late exit
			// cannot remove the new one.
			_log.Information("Route of streaming process for node {NodeId} changed ({Old} -> {New}); restarting it", nodeId, existing.Route.Kind, spawnParams.Route.Kind);
			existing.Replaced = true;
			_handles.TryRemove(new KeyValuePair<string, Handle>(nodeId, existing));
			try { existing.Process.Kill(entireProcessTree: true); }
			catch (Exception ex) { _log.Warning(ex, "Failed to kill streaming process for node {NodeId} on a route change", nodeId); }
		}

		var args = BuildStreamingArguments(spawnParams);
		_log.Debug("Spawning streaming claude process for node {NodeId}. Args={Args}", nodeId, args);

		var process = _launcher.Start(spawnParams.ClaudePath, args, spawnParams.WorkingDirectory,
			spawnParams.ProfileConfigDir, spawnParams.Route, nodeId);
		if (process == null)
		{
			_log.Error("Failed to start streaming claude process for node {NodeId}. Path={ClaudePath}",
				nodeId, spawnParams.ClaudePath);
			onEvent(new ClaudeStreamEvent
			{
				Type    = "system",
				Subtype = "error",
				IsError = true,
				Content = $"Could not launch claude at '{spawnParams.ClaudePath}' in Streaming Session Mode.",
			});
			throw new InvalidOperationException("Failed to start streaming claude process");
		}

		var handle = new Handle { Process = process, OnEvent = onEvent, Route = spawnParams.Route };
		_handles[nodeId] = handle;

		_ = ReadLoopAsync(nodeId, handle);
		_ = DrainStderrAsync(nodeId, handle);

		return true;
	}

	public async Task SendTurnAsync(string nodeId, string userMessage, CancellationToken cancellationToken, Action<ClaudeStreamEvent>? onTurnEvent = null)
	{
		if (!_handles.TryGetValue(nodeId, out var handle))
			throw new InvalidOperationException($"No streaming process is alive for node {nodeId}");

		var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

		// PendingTurn is set under the write lock, so an injection cannot get onto stdin ahead of the turn's own line.
		await handle.WriteLock.WaitAsync(cancellationToken);
		try
		{
			lock (handle.Lock)
			{
				handle.PendingTurn  = tcs;
				handle.TurnObserver = onTurnEvent;
				// A message written into a turn that was cancelled (not its process) stays outstanding: the process still reads it.
				handle.Withheld = null;
				handle.Silence?.Cancel();
				handle.CarriedInputTokens  = 0;
				handle.CarriedOutputTokens = 0;
				handle.CarriedCostUsd      = 0;
			}

			var line = BuildStreamInputLine(userMessage, Guid.NewGuid().ToString());
			_log.Debug("Writing streaming turn to node {NodeId} stdin ({Length} chars)", nodeId, userMessage.Length);
			await handle.Process.StandardInput.WriteLineAsync(line);
			await handle.Process.StandardInput.FlushAsync(cancellationToken);
		}
		finally
		{
			handle.WriteLock.Release();
		}

		using var reg = cancellationToken.Register(() => tcs.TrySetCanceled());
		await tcs.Task;
	}

	/// <inheritdoc />
	public async Task<bool> InjectAsync(string nodeId, string userMessage, InjectionCallbacks? callbacks = null, CancellationToken cancellationToken = default)
	{
		if (!_handles.TryGetValue(nodeId, out var handle))
			return false;

		await handle.WriteLock.WaitAsync(cancellationToken);
		try
		{
			var uuid = Guid.NewGuid().ToString();
			lock (handle.Lock)
			{
				if (handle.PendingTurn is not { Task.IsCompleted: false } || !IsAlive(nodeId))
					return false;

				// Recorded before the write: the echo can arrive before the write returns.
				handle.Injected.Add((uuid, callbacks));
			}

			try
			{
				_log.Information("Injecting a message into the running turn of node {NodeId} ({Length} chars, uuid {Uuid})", nodeId, userMessage.Length, uuid);
				// Not cancellable from here on: a half-written line would corrupt the next one.
				await handle.Process.StandardInput.WriteLineAsync(BuildStreamInputLine(userMessage, uuid));
				await handle.Process.StandardInput.FlushAsync(CancellationToken.None);
				return true;
			}
			catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
			{
				_log.Warning(ex, "Failed to inject a message into the streaming process for node {NodeId}", nodeId);
				// Already gone: the process died and its reader reported the message as unconfirmed, so the caller must not handle it a second time.
				lock (handle.Lock) return handle.Injected.RemoveAll(i => i.Uuid == uuid) == 0;
			}
		}
		finally
		{
			handle.WriteLock.Release();
		}
	}

	public ModelRoute? GetRoute(string nodeId) =>
		_handles.TryGetValue(nodeId, out var handle) && IsAlive(nodeId) ? handle.Route : null;

	public StreamingProcessIdentity? GetProcessIdentity(string nodeId)
	{
		if (!_handles.TryGetValue(nodeId, out var handle))
			return null;
		try { return handle.Process.HasExited ? null : new StreamingProcessIdentity(handle.Process.Id, handle.Process.StartTime.ToUniversalTime()); }
		catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
	}

	public bool IsTurnPending(string nodeId)
	{
		if (!_handles.TryGetValue(nodeId, out var handle))
			return false;
		lock (handle.Lock) return handle.PendingTurn != null;
	}

	public bool IsAlive(string nodeId)
	{
		if (!_handles.TryGetValue(nodeId, out var handle))
			return false;
		try { return !handle.Process.HasExited; }
		catch { return false; }
	}

	public void Stop(string nodeId)
	{
		if (!_handles.TryGetValue(nodeId, out var handle))
			return;

		_log.Information("Stopping streaming claude process for node {NodeId}", nodeId);
		try { handle.Process.Kill(entireProcessTree: true); }
		catch (Exception ex) { _log.Warning(ex, "Failed to kill streaming process for node {NodeId}", nodeId); }
		// Removal from _handles, failing any pending turn, and raising ProcessExited all happen in
		// ReadLoopAsync's finally block once the kill above causes stdout to close — single source
		// of truth for "this process has actually exited," whether self-exited or killed here.
	}

	public void TerminateAll()
	{
		foreach (var nodeId in _handles.Keys)
			Stop(nodeId);
	}

	private async Task ReadLoopAsync(string nodeId, Handle handle)
	{
		try
		{
			string? line;
			while ((line = await handle.Process.StandardOutput.ReadLineAsync()) != null)
			{
				if (string.IsNullOrWhiteSpace(line))
					continue;

				_log.Debug("streaming stdout [{NodeId}]: {Line}", nodeId, line);

				lock (handle.DeliveryLock)
				{
					ProcessLine(nodeId, handle, line);
					WatchSilence(nodeId, handle);
				}
			}
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "Streaming read loop ended for node {NodeId}", nodeId);
		}
		finally
		{
			_handles.TryRemove(new KeyValuePair<string, Handle>(nodeId, handle));

			TaskCompletionSource<bool>? pending;
			(string Uuid, InjectionCallbacks? Callbacks)[] lost;
			lock (handle.Lock)
			{
				pending = handle.PendingTurn;
				lost    = [.. handle.Injected];
				handle.Injected.Clear();
			}

			// Before the turn fails, so the messages are first in the queue when the next turn starts.
			ReportUnconfirmed(nodeId, lost);
			pending?.TrySetException(new InvalidOperationException("Streaming process exited before this turn completed"));

			try { if (!handle.Process.HasExited) handle.Process.Kill(entireProcessTree: true); }
			catch { /* already gone */ }

			if (!handle.Replaced)
				ProcessExited?.Invoke(nodeId);
		}
	}

	/// <summary>One stdout line: an echo of an injected message, and the events it carries. Caller holds the delivery lock.</summary>
	private void ProcessLine(string nodeId, Handle handle, string line)
	{
		if (ClaudeStreamEventParser.TryParseReplayedUuid(line) is { } echoed)
		{
			InjectionCallbacks? callbacks = null;
			lock (handle.Lock)
			{
				var index = handle.Injected.FindIndex(i => i.Uuid == echoed);
				if (index >= 0)
				{
					callbacks = handle.Injected[index].Callbacks;
					handle.Injected.RemoveAt(index);
					_log.Information("Injected message {Uuid} confirmed by node {NodeId}", echoed, nodeId);
				}
			}

			Report(nodeId, callbacks?.Confirmed);
		}

		foreach (var parsed in ClaudeStreamEventParser.ParseEvents(line))
		{
			var evt = parsed;
			if (evt.Type == Constants.Turns.EventTypes.Result)
			{
				evt = WithOwnCost(nodeId, handle, evt);

				if (HoldsResult(handle, evt))
				{
					_log.Information("Result of node {NodeId} does not end the turn: an injected message is outstanding", nodeId);
					// The result is withheld, so its error text reaches the transcript as a system error instead of being lost.
					if (evt.IsError && !string.IsNullOrWhiteSpace(evt.Content))
						Deliver(handle, new ClaudeStreamEvent
						{
							Type    = Constants.Turns.EventTypes.System,
							Subtype = Constants.Turns.EventSubtypes.Error,
							IsError = true,
							Content = evt.Content,
						});
					continue;
				}

				evt = WithCarriedUsage(handle, evt);
			}

			Deliver(handle, evt);

			if (evt.Type == Constants.Turns.EventTypes.Result)
				CompleteTurn(handle);
		}
	}

	/// <summary>
	/// ISSUE.019: the CLI's <c>total_cost_usd</c> is the running total of the process, so the cost of one result is the difference to the total
	/// the process reported before. A result without a total (0) adds nothing. A total below the previous one means a process this manager did
	/// not see being replaced: it is taken as is and logged.
	/// </summary>
	private static ClaudeStreamEvent WithOwnCost(string nodeId, Handle handle, ClaudeStreamEvent result)
	{
		var total = result.CostUsd;
		if (total <= 0)
			return result.WithCost(0);

		double cost;
		lock (handle.Lock)
		{
			var previous = handle.LastTotalCostUsd;
			if (total < previous)
			{
				_log.Warning("Node {NodeId}: the process's total cost went down ({Previous} -> {Total}); taking the new value as the cost of the turn",
					nodeId, previous, total);
				cost = total;
			}
			else
			{
				cost = total - previous;
			}

			handle.LastTotalCostUsd = total;
		}

		return result.WithCost(cost);
	}

	/// <summary>
	/// FR.12.40: restarts the silence timer after each line while a result is withheld for a message not echoed yet; stops it otherwise.
	/// </summary>
	private void WatchSilence(string nodeId, Handle handle)
	{
		CancellationToken token;
		lock (handle.Lock)
		{
			handle.Silence?.Cancel();
			handle.Silence = null;
			if (handle.PendingTurn == null || handle.Withheld == null || handle.Injected.Count == 0)
				return;

			handle.Silence = new CancellationTokenSource();
			token = handle.Silence.Token;
		}

		_ = EndUnconfirmedAsync(nodeId, handle, token);
	}

	/// <summary>The process stayed silent: the message was never confirmed, so the turn ends with the withheld result and says so.</summary>
	private async Task EndUnconfirmedAsync(string nodeId, Handle handle, CancellationToken silence)
	{
		try
		{
			await Task.Delay(_unconfirmedTimeout, silence);
			lock (handle.DeliveryLock)
			{
				(string Uuid, InjectionCallbacks? Callbacks)[] unconfirmed;
				ClaudeStreamEvent result;
				lock (handle.Lock)
				{
					if (silence.IsCancellationRequested || handle.PendingTurn == null || handle.Withheld == null || handle.Injected.Count == 0)
						return;

					unconfirmed = [.. handle.Injected];
					handle.Injected.Clear();
					// The carried usage already counts the withheld result.
					result = new ClaudeStreamEvent
					{
						Type         = handle.Withheld.Type,
						Subtype      = handle.Withheld.Subtype,
						SessionId    = handle.Withheld.SessionId,
						IsError      = handle.Withheld.IsError,
						Content      = handle.Withheld.Content,
						InputTokens  = handle.CarriedInputTokens,
						OutputTokens = handle.CarriedOutputTokens,
						CostUsd      = handle.CarriedCostUsd,
						Timestamp    = handle.Withheld.Timestamp,
					};
					handle.Withheld            = null;
					handle.CarriedInputTokens  = 0;
					handle.CarriedOutputTokens = 0;
					handle.CarriedCostUsd      = 0;
				}

				_log.Warning("Node {NodeId}: {Count} injected message(s) were not echoed within {Timeout}; the turn ends without them",
					nodeId, unconfirmed.Length, _unconfirmedTimeout);
				ReportUnconfirmed(nodeId, unconfirmed);
				Deliver(handle, result);
				CompleteTurn(handle);
			}
		}
		catch (OperationCanceledException)
		{
			// The process spoke again, or the turn is over.
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "Ending the turn of node {NodeId} after an unconfirmed injection failed", nodeId);
		}
	}

	/// <summary>Last message first: each one goes back to the front of the queue, so they keep their order.</summary>
	private static void ReportUnconfirmed(string nodeId, IReadOnlyList<(string Uuid, InjectionCallbacks? Callbacks)> injected)
	{
		for (var i = injected.Count - 1; i >= 0; i--)
			Report(nodeId, injected[i].Callbacks?.Unconfirmed);
	}

	private static void Report(string nodeId, Action? callback)
	{
		try
		{
			callback?.Invoke();
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "Reporting an injected message of node {NodeId} failed", nodeId);
		}
	}

	private static void CompleteTurn(Handle handle)
	{
		TaskCompletionSource<bool>? pending;
		lock (handle.Lock)
		{
			pending             = handle.PendingTurn;
			handle.PendingTurn  = null;
			handle.TurnObserver = null;
			handle.Withheld     = null;
		}

		pending?.TrySetResult(true);
	}

	/// <summary>Hands one event to the process's primary callback and then to the turn's observer.</summary>
	private static void Deliver(Handle handle, ClaudeStreamEvent evt)
	{
		handle.OnEvent(evt);

		Action<ClaudeStreamEvent>? observer;
		lock (handle.Lock) observer = handle.TurnObserver;
		observer?.Invoke(evt);
	}

	/// <summary>
	/// FR.12.40: a result that arrives while an injected message has not been echoed yet does not end the turn (the CLI runs the message as a
	/// follow-on turn). Its usage and cost are kept for the result that does.
	/// </summary>
	private static bool HoldsResult(Handle handle, ClaudeStreamEvent result)
	{
		lock (handle.Lock)
		{
			if (handle.PendingTurn == null || handle.Injected.Count == 0)
				return false;

			handle.Withheld = result;

			handle.CarriedInputTokens  += result.InputTokens;
			handle.CarriedOutputTokens += result.OutputTokens;
			handle.CarriedCostUsd      += result.CostUsd;
			return true;
		}
	}

	/// <summary>
	/// The result that ends the turn, with the tokens and the cost of the withheld results added. <c>usage</c> counts one CLI turn, so tokens are
	/// summed; the cost of each result is already its own share of the process's running total (<see cref="WithOwnCost"/>), so costs are summed too.
	/// </summary>
	private static ClaudeStreamEvent WithCarriedUsage(Handle handle, ClaudeStreamEvent result)
	{
		lock (handle.Lock)
		{
			if (handle.CarriedInputTokens == 0 && handle.CarriedOutputTokens == 0 && handle.CarriedCostUsd == 0)
				return result;

			var merged = new ClaudeStreamEvent
			{
				Type         = result.Type,
				Subtype      = result.Subtype,
				SessionId    = result.SessionId,
				IsError      = result.IsError,
				Content      = result.Content,
				InputTokens  = result.InputTokens + handle.CarriedInputTokens,
				OutputTokens = result.OutputTokens + handle.CarriedOutputTokens,
				CostUsd      = result.CostUsd + handle.CarriedCostUsd,
				Timestamp    = result.Timestamp,
			};
			handle.CarriedInputTokens  = 0;
			handle.CarriedOutputTokens = 0;
			handle.CarriedCostUsd      = 0;
			return merged;
		}
	}

	private async Task DrainStderrAsync(string nodeId, Handle handle)
	{
		try
		{
			string? line;
			while ((line = await handle.Process.StandardError.ReadLineAsync()) != null)
			{
				if (!string.IsNullOrWhiteSpace(line))
					_log.Warning("streaming stderr [{NodeId}]: {Line}", nodeId, line.Trim());
			}
		}
		catch
		{
			// Process gone — ReadLoopAsync's finally already handles cleanup/notification.
		}
	}

	private static string BuildStreamInputLine(string text, string uuid)
	{
		var payload = new
		{
			type = "user",
			uuid,
			message = new
			{
				role = "user",
				content = new object[] { new { type = "text", text } },
			},
		};
		return JsonSerializer.Serialize(payload);
	}

	private static string BuildStreamingArguments(StreamingSpawnParams p)
	{
		// --input-format stream-json keeps stdin open for multiple turns (FR.19.2) — verified
		// against the installed CLI (Stage 1 spike) to not exit after emitting a result event,
		// unlike the default text input format used by One-shot Mode.
		// --replay-user-messages echoes every stdin line with its uuid, which tells an injected message apart (FR.12.40).
		var args = "--input-format stream-json --output-format stream-json --verbose --dangerously-skip-permissions --replay-user-messages -p";
		if (!string.IsNullOrEmpty(p.SessionId))
			args += $" --resume {p.SessionId}";
		if (!string.IsNullOrEmpty(p.Model))
			args += $" --model {p.Model}";
		if (!string.IsNullOrEmpty(p.Effort))
			args += $" --effort {p.Effort}";
		if (!string.IsNullOrEmpty(p.McpConfigPath))
			args += $" --mcp-config \"{p.McpConfigPath}\"";
		if (p.StrictMcpConfig)
			args += " --strict-mcp-config";
		if (p.DisableTools)
			args += " --tools \"\"";
		else if (p.LocalToolSpec != null)
			args += $" --tools \"{string.Join(' ', p.LocalToolSpec.NativeToolNames)}\"";
		if (p.Chrome)
			args += " --chrome";
		// No --disallowed-tools here — Streaming Session Mode omits the native-scheduling hard
		// block (FR.19.10); the redirect itself is also omitted from the instruction block (FR.19.9).
		return args;
	}
}
