using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Models.Turns;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Turns;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>
/// Reload session (FR.11.15, tdcp-spec 10.A16; TC.ME.06 to TC.ME.08): <c>session.reload</c> stops a live streaming process, clears the session's
/// resumability-cache entry and keeps its Claude session id. Over a real registry, through <see cref="SessionOptionsRpcModule"/>.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class SessionReloadTests : IDisposable
{
	private readonly TreeMutationTestEnv _env = new();
	private readonly BusyTurnEngine _engine = new();
	private readonly ScriptedStreamingManager _streaming = new();
	private readonly SharedLockTurnService _turns = new();
	private readonly RecordingResumabilityCache _cache = new();
	private readonly SessionOptionsRpcModule _module;
	private readonly SessionNodeModel _session;
	private readonly List<string> _settingsChanged = [];

	public SessionReloadTests()
	{
		var service = new SessionOptionsService(_env.Registry, _env.Settings, _engine, new FixedSettingsResolver(), TestEngines.Claude(_streaming, _env.Settings), _turns, _cache);
		_module = new SessionOptionsRpcModule(service);
		_session = _env.AddSession(_env.AddDirectory("proj"), "S");
		_session.ClaudeSessionId = "claude-1";
		_env.Registry.SessionSettingsChanged += (_, e) => _settingsChanged.Add(e.NodeId);
	}

	public void Dispose() => _env.Dispose();

	// Loopback only: called through the registry directly (the remote helper refuses methods that are not remote-callable).
	private async Task<SessionReloadResult> Reload(string? nodeId = null) =>
		(SessionReloadResult)(await RemoteTestHelpers.CallRawAsync(_module, RemoteProtocol.SessionOptions.ReloadMethod, $"{{\"nodeId\":\"{nodeId ?? _session.NodeId}\"}}"))!;

	private void StartProcess() =>
		_streaming.EnsureStarted(_session.NodeId, new StreamingSpawnParams("wd", "claude", null, null, null, null, null, ModelRoute.Anthropic, false, false), _ => { });

	// ── TC.ME.06 ────────────────────────────────────────────────────────────────

	[Fact]
	public async Task Reload_WithALiveProcess_StopsIt_AndKeepsTheClaudeSessionId()
	{
		StartProcess();

		var result = await Reload();

		Assert.True(result.Reloaded);
		Assert.Equal([_session.NodeId], _streaming.Stopped);
		Assert.Equal("claude-1", _session.ClaudeSessionId);   // not detached: the next send resumes the same conversation
		Assert.Empty(_session.PriorClaudeSessionIds);
		Assert.Equal([_session.NodeId], _settingsChanged);   // session.changed for the clients
	}

	[Fact]
	public async Task Reload_WhileATurnRuns_IsNotRefused()
	{
		StartProcess();
		_engine.Busy = true;

		var result = await Reload();

		Assert.True(result.Reloaded);
		Assert.Equal([_session.NodeId], _streaming.Stopped);
		Assert.Equal("claude-1", _session.ClaudeSessionId);
	}

	// ── TC.ME.07 ────────────────────────────────────────────────────────────────

	[Fact]
	public async Task Reload_WithoutAProcess_ReportsFalse_AndStopsNothing()
	{
		var result = await Reload();

		Assert.False(result.Reloaded);
		Assert.Empty(_streaming.Stopped);
		Assert.Equal("claude-1", _session.ClaudeSessionId);
	}

	[Fact]
	public async Task Reload_UnknownSession_IsAUserFacingError()
	{
		var error = await Assert.ThrowsAsync<TdcpException>(() => Reload("nope"));

		Assert.Equal("Session not found", error.Message);
		Assert.Empty(_cache.Invalidated);
	}

	[Fact]
	public async Task Reload_MissingNodeId_IsInvalidParams() =>
		await Assert.ThrowsAsync<TdcpInvalidParamsException>(() => RemoteTestHelpers.CallRawAsync(_module, RemoteProtocol.SessionOptions.ReloadMethod, "{}"));

	[Fact]
	public void Reload_IsRegisteredLoopbackOnly()
	{
		var registry = new TdcpMethodRegistry();
		_module.Register(registry);

		var entry = registry.Entries.Single(e => e.Name == "session.reload");
		Assert.False(entry.RemoteCallable);
	}

	// ── TC.ME.08 ────────────────────────────────────────────────────────────────

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Reload_ClearsTheResumabilityCacheEntry_WithAndWithoutAProcess(bool alive)
	{
		if (alive)
			StartProcess();

		await Reload();

		Assert.Equal([_session.NodeId], _cache.Invalidated);
	}

	private sealed class RecordingResumabilityCache : ISessionResumabilityCache
	{
		public List<string> Invalidated { get; } = [];

		public event Action<IReadOnlyList<string>>? Changed { add { } remove { } }

		public bool? TryGet(string nodeId) => null;

		public IReadOnlyList<string> Refresh() => [];

		public void Start()
		{
		}

		public void Invalidate(string nodeId) => Invalidated.Add(nodeId);

		public void Dispose()
		{
		}
	}

	private sealed class BusyTurnEngine : ITurnEngine
	{
		public bool Busy { get; set; }

		public bool IsBusy(string nodeId) => Busy;
		public void SendCorrection(SessionNodeModel node, TurnSettings settings, string prompt) { }
		public Task<TurnOutcome> RunAsync(TurnRequest request, ITurnObserver? observer = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public bool CancelRuns(string nodeId) => false;
		public void ReleaseObserver(string nodeId, ITurnObserver observer) { }
	}

	private sealed class FixedSettingsResolver : ITurnSettingsResolver
	{
		public Task<TurnSettings> ResolveAsync(SessionNodeModel node, TurnOptionsModel? options) =>
			Task.FromResult(new TurnSettings(null, null, null, null, ModelRoute.Anthropic, false, false, null, null));
	}
}
