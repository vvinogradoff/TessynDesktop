using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;
using static TessynDesktop.Tests.Services.Orchestration.McpOrchestrationEnv;
using static TessynDesktop.Tests.Services.Orchestration.OrchestrationFixture;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>
/// TC.15.10 to TC.15.13: the <c>move_session</c> tool (FR.15.24) on the <see cref="McpOrchestrationEnv"/> setup: a real registry, the real
/// <c>OrchestrationPolicy</c>, the fixture catalogs and tiers. Callers: Cl (Opus), ClS (Sonnet), Gp (gpt-x-astra, tier 3), Ap (api:kimi-k3, tier 3).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class AgentMcpServerMoveSessionTests : IAsyncLifetime
{
	private const string Tool = "move_session";

	private McpOrchestrationEnv _e = null!;
	private readonly List<TreeChangedEventArgs> _tree = new();
	private readonly List<string> _settingsEvents = new();

	public async Task InitializeAsync()
	{
		_e = await McpOrchestrationEnv.CreateAsync();
		_e.Registry.TreeChanged            += (_, e) => _tree.Add(e);
		_e.Registry.SessionSettingsChanged += (_, e) => _settingsEvents.Add(e.NodeId);
	}

	public Task DisposeAsync()
	{
		_e.Dispose();
		return Task.CompletedTask;
	}

	private SessionNodeModel Top(string name, string model) => _e.Caller(name, model);

	private Task<JsonNode> Move(SessionNodeModel caller, SessionNodeModel target, string under, string? model = null)
	{
		var args = Args(("nodeId", target.NodeId), ("under", under));
		if (model != null)
			args["model"] = model;
		return _e.Call(Tool, args, caller);
	}

	private Task<string> MoveError(SessionNodeModel caller, SessionNodeModel target, string under, string? model = null) =>
		ErrorOf(() => Move(caller, target, under, model));

	private static string ShortOf(SessionNodeModel node) => node.NodeId[..Constants.Agent.ShortNodeIdMinLength];

	private List<string> EntriesOf(SessionNodeModel node) => _e.Files.Appended.Where(a => a.FileName == node.FileName).Select(a => a.Content).ToList();

	private void AssertUnchanged(SessionNodeModel node, string? supervisorId, int depth, string? model)
	{
		Assert.Equal(supervisorId, node.SupervisorNodeId);
		Assert.Equal(depth, node.OrchestrationDepth);
		Assert.Equal(model, node.ModelId);
	}

	// The real tree.snapshot and tree.workers over the same registry (FR.15.24, TC.15.12).
	private TdcpDispatcher TreeRpc()
	{
		var activity = new ActivityByNodeService();
		var states   = new SessionStateBuilder(_e.Registry, TestEngines.Claude(new FakeStreamingManagerForTurnService()), new FakeAttentionService(), activity);
		return new TdcpDispatcher(
		[
			new TreeRemoteRpcModule(new RemoteTreeReader(_e.F.Settings), _e.Registry, states, activity, new TreeVersionTracker(), new FakeDirectoryLabelService(),
				new InProcFakeIndexService(), new FakeSessionSearchService()),
		]);
	}

	private async Task<JsonNode> Rpc(string method, string paramsJson = "{}")
	{
		var request  = $$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}","params":{{paramsJson}}}""";
		var response = await TreeRpc().HandleTextAsync(request, TdcpTransport.Relay, CancellationToken.None);
		return response["result"] ?? throw new InvalidOperationException("Unexpected error response: " + response["error"]);
	}

	/// <summary>The top-level rows of tree.snapshot: id to workerCount.</summary>
	private async Task<Dictionary<string, int>> SnapshotRows()
	{
		var result = await Rpc("tree.snapshot");
		return result["directories"]!.AsArray()
			.SelectMany(d => d!["sessions"]!.AsArray())
			.ToDictionary(n => n!["id"]!.GetValue<string>(), n => n!["workerCount"]?.GetValue<int>() ?? 0);
	}

	private async Task<List<string>> WorkersRpc(SessionNodeModel supervisor)
	{
		var result = await Rpc("tree.workers", $$"""{"supervisorId":"{{supervisor.NodeId}}"}""");
		return result["workers"]!.AsArray().Select(n => n!["id"]!.GetValue<string>()).ToList();
	}

	private async Task<List<string>> ListLines(SessionNodeModel caller) =>
		TextOf(await _e.Call("list_sessions", Args(), caller)).Split('\n').ToList();


	// ---- TC.15.10 ----

	[Fact]
	public void ToolsList_MoveSession_DeclaresArguments_AndDescription()
	{
		var tool = ToolsList()["tools"]!.AsArray().Single(t => t!["name"]!.GetValue<string>() == Tool)!;

		Assert.Equal(
			"Move a session that has no workers of its own: under another session (it becomes that session's worker), or to the top level with under=\"top\". " +
			"Use it to adopt an existing session as a worker, or to hand a worker over to the user as a top-level session. " +
			"model= optionally changes its model in the same step (worker rules apply against the new supervisor). " +
			"Only for top-level sessions on an orchestration-level model. " + Constants.Agent.ProviderGuidance,
			tool["description"]!.GetValue<string>());
		Assert.Equal(["nodeId", "under"], tool["inputSchema"]!["required"]!.AsArray().Select(v => v!.GetValue<string>()));
		Assert.Equal(["nodeId", "under", "model"], tool["inputSchema"]!["properties"]!.AsObject().Select(p => p.Key));
	}

	[Fact]
	public async Task MoveSession_UnderCaller_TopLevelBecomesWorker()
	{
		var target = Top("T", Sonnet);
		var index  = _e.Dir.Sessions.IndexOf(target);

		var text = TextOf(await Move(_e.Cl, target, _e.Cl.NodeId));

		Assert.Equal($"Moved 'T' ({target.NodeId}): now a worker of 'Cl' ({_e.Cl.NodeId}), depth 1.", text);
		Assert.Equal(_e.Cl.NodeId, target.SupervisorNodeId);
		Assert.Equal(1, target.OrchestrationDepth);
		Assert.Equal(Sonnet, target.ModelId);
		Assert.Equal(index, _e.Dir.Sessions.IndexOf(target));
	}

	[Fact]
	public async Task MoveSession_UnderOtherSession_DepthIsSupervisorPlusOne()
	{
		var worker = _e.AddWorker(_e.Cl, "W", Sonnet);
		var target = Top("T", Sonnet);

		var text = TextOf(await Move(_e.Cl, target, worker.NodeId));

		Assert.Equal($"Moved 'T' ({target.NodeId}): now a worker of 'W' ({worker.NodeId}), depth 2.", text);
		Assert.Equal(worker.NodeId, target.SupervisorNodeId);
		Assert.Equal(2, target.OrchestrationDepth);
	}

	[Fact]
	public async Task MoveSession_Top_WorkerBecomesTopLevel()
	{
		var worker = _e.AddWorker(_e.Cl, "W", Sonnet);
		var index  = _e.Dir.Sessions.IndexOf(worker);

		var text = TextOf(await Move(_e.Cl, worker, "top"));

		Assert.Equal($"Moved 'W' ({worker.NodeId}): now a top-level session.", text);
		Assert.Null(worker.SupervisorNodeId);
		Assert.Equal(0, worker.OrchestrationDepth);
		Assert.Equal(index, _e.Dir.Sessions.IndexOf(worker));
	}

	[Fact]
	public async Task MoveSession_ShortIdsAndTopCaseInsensitive_Resolved()
	{
		var target = Top("T", Sonnet);

		await _e.Call(Tool, Args(("nodeId", ShortOf(target)), ("under", ShortOf(_e.Cl))), _e.Cl);
		Assert.Equal(_e.Cl.NodeId, target.SupervisorNodeId);

		await _e.Call(Tool, Args(("nodeId", ShortOf(target)), ("under", "TOP")), _e.Cl);
		Assert.Null(target.SupervisorNodeId);
		Assert.Equal(0, target.OrchestrationDepth);

		await _e.Call(Tool, Args(("nodeId", ShortOf(target)), ("under", " Top ")), _e.Cl);   // already there: nothing changes
		Assert.Null(target.SupervisorNodeId);
	}

	[Fact]
	public async Task MoveSession_WhereItAlreadyIs_NoModel_ReportsNothingChanged()
	{
		var target = Top("T", Sonnet);
		var worker = _e.AddWorker(_e.Cl, "W", Sonnet);
		_tree.Clear();
		_settingsEvents.Clear();
		var entries = _e.Files.Appended.Count;

		var top = TextOf(await Move(_e.Cl, target, "top"));
		var same = TextOf(await Move(_e.Cl, worker, _e.Cl.NodeId));
		var sameWithModel = TextOf(await Move(_e.Cl, worker, _e.Cl.NodeId, Sonnet));   // the model it already has

		Assert.Equal($"'T' ({target.NodeId}) is already there; nothing changed.", top);
		Assert.Equal($"'W' ({worker.NodeId}) is already there; nothing changed.", same);
		Assert.Equal($"'W' ({worker.NodeId}) is already there; nothing changed.", sameWithModel);
		Assert.Empty(_tree);
		Assert.Empty(_settingsEvents);
		Assert.Equal(entries, _e.Files.Appended.Count);
	}

	[Fact]
	public async Task MoveSession_WorkerCaller_Refused()
	{
		var worker = _e.AddWorker(_e.Cl, "W", Opus);   // an Opus worker: only its being a worker is the reason
		var target = Top("T", Sonnet);

		Assert.Equal("move_session is for top-level orchestrators: a worker reports to its supervisor instead.", await MoveError(worker, target, _e.Cl.NodeId));
		AssertUnchanged(target, null, 0, Sonnet);
	}

	[Fact]
	public async Task MoveSession_CallerBelowTier3_Refused()
	{
		var target = Top("T", Sonnet);
		var gptTier2 = Top("GptSol", "gpt-x-sol");
		var apiTier2 = Top("ApiFlash", "api:deepseek-flash");

		Assert.Equal("move_session needs an orchestration-level model (tier 3 or higher). Your model: 'claude-sonnet-5-5' (tier 2).", await MoveError(_e.ClS, target, _e.ClS.NodeId));
		Assert.Equal("move_session needs an orchestration-level model (tier 3 or higher). Your model: 'gpt-x-sol' (tier 2).", await MoveError(gptTier2, target, gptTier2.NodeId));
		Assert.Equal("move_session needs an orchestration-level model (tier 3 or higher). Your model: 'api:deepseek-flash' (tier 2).", await MoveError(apiTier2, target, apiTier2.NodeId));
		AssertUnchanged(target, null, 0, Sonnet);

		// A GPT or API caller of tier 3 is allowed.
		var w1 = _e.AddWorker(_e.Cl, "W1", Sonnet);
		var w2 = _e.AddWorker(_e.Cl, "W2", Sonnet);
		await Move(_e.Gp, w1, "top");
		await Move(_e.Ap, w2, "top");
		Assert.Null(w1.SupervisorNodeId);
		Assert.Null(w2.SupervisorNodeId);
	}

	[Fact]
	public async Task MoveSession_CallerTierFromRunningTurn()
	{
		var w1 = _e.AddWorker(_e.Cl, "W1", Sonnet);
		var w2 = _e.AddWorker(_e.Cl, "W2", Sonnet);

		using (_e.F.Turns.Track(_e.ClS.NodeId, Opus))   // stored Sonnet, running an Opus turn: may move
			await Move(_e.ClS, w1, "top");
		Assert.Null(w1.SupervisorNodeId);

		using (_e.F.Turns.Track(_e.Cl.NodeId, Sonnet))   // stored Opus, running a Sonnet turn: may not
			Assert.StartsWith("move_session needs an orchestration-level model (tier 3 or higher). Your model: 'claude-sonnet-5-5' (tier 2).", await MoveError(_e.Cl, w2, "top"));
		Assert.Equal(_e.Cl.NodeId, w2.SupervisorNodeId);
	}

	[Fact]
	public async Task MoveSession_Self_Refused()
	{
		Assert.Equal("A session cannot move itself.", await MoveError(_e.Cl, _e.Cl, "top"));
		Assert.Equal("A session cannot move itself.", await MoveError(_e.Cl, _e.Cl, _e.ClS.NodeId));
		AssertUnchanged(_e.Cl, null, 0, Opus);
	}

	[Fact]
	public async Task MoveSession_TargetWithWorkers_Refused()
	{
		var target = Top("T", Sonnet);
		_e.AddWorker(target, "W1", Haiku);
		_e.AddWorker(target, "W2", Haiku);

		Assert.Equal("'T' has 2 worker(s); only a session without workers can be moved.", await MoveError(_e.Cl, target, _e.Cl.NodeId));
		Assert.Equal("'T' has 2 worker(s); only a session without workers can be moved.", await MoveError(_e.Cl, target, "top"));
		AssertUnchanged(target, null, 0, Sonnet);
	}

	[Fact]
	public async Task MoveSession_UnderItself_Refused()
	{
		var target = Top("T", Sonnet);

		Assert.Equal("A session cannot be moved under itself.", await MoveError(_e.Cl, target, target.NodeId));
		AssertUnchanged(target, null, 0, Sonnet);
	}

	[Fact]
	public async Task MoveSession_DepthLimit_Refused()
	{
		var chain = _e.Cl;
		for (var depth = 1; depth <= Constants.Agent.MaxOrchestrationDepth; depth++)
			chain = _e.AddWorker(chain, "D" + depth, Haiku);
		var target = Top("T", Haiku);

		Assert.Equal("Orchestration depth limit exceeded (max 5). This session is at depth 5.", await MoveError(_e.Cl, target, chain.NodeId));
		AssertUnchanged(target, null, 0, Haiku);

		await Move(_e.Cl, target, chain.SupervisorNodeId!);   // one level up: depth 5 is allowed
		Assert.Equal(5, target.OrchestrationDepth);
	}

	[Fact]
	public async Task MoveSession_DemoteWithOpenFocusItems_Refused()
	{
		var target = Top("T", Sonnet);
		_e.Attention.Post(target, [new AttentionPostRequestModel { Kind = AttentionKind.Ask, Title = "Which way?", Body = "Pick one" }]);

		Assert.Equal("'T' has 1 open Focus item(s); they must be resolved before it becomes a worker.", await MoveError(_e.Cl, target, _e.Cl.NodeId));
		AssertUnchanged(target, null, 0, Sonnet);

		await Move(_e.Cl, target, "top");   // kept top-level: no refusal
		Assert.Null(target.SupervisorNodeId);
	}

	[Fact]
	public async Task MoveSession_BusyTarget_Refused()
	{
		var target = Top("T", Sonnet);
		var turnLock = _e.Turns.GetTurnLock(target.NodeId);
		Assert.True(turnLock.Wait(0));   // a running or queued turn holds the lock
		try
		{
			Assert.Equal("'T' is busy; stop it or wait for its turn to finish.", await MoveError(_e.Cl, target, _e.Cl.NodeId));
			AssertUnchanged(target, null, 0, Sonnet);
			Assert.Empty(_e.Files.Appended);
		}
		finally
		{
			turnLock.Release();
		}

		await Move(_e.Cl, target, _e.Cl.NodeId);
		Assert.Equal(_e.Cl.NodeId, target.SupervisorNodeId);
		Assert.True(turnLock.Wait(0), "the lock is released after the move");
		turnLock.Release();
	}

	[Fact]
	public async Task MoveSession_MissingArgs_UnknownOrAmbiguousIds_Refused()
	{
		var target = Top("T", Sonnet);

		Assert.Equal("'nodeId' is required", await ErrorOf(() => _e.Call(Tool, Args(("under", "top")), _e.Cl)));
		Assert.Equal("'under' is required", await ErrorOf(() => _e.Call(Tool, Args(("nodeId", target.NodeId)), _e.Cl)));
		Assert.StartsWith("Session id 'abc' is too short", await ErrorOf(() => _e.Call(Tool, Args(("nodeId", "abc"), ("under", "top")), _e.Cl)));
		Assert.StartsWith("Session id 'abc' is too short", await ErrorOf(() => _e.Call(Tool, Args(("nodeId", target.NodeId), ("under", "abc")), _e.Cl)));
		Assert.Equal("Session not found: ffffffffffff", await ErrorOf(() => _e.Call(Tool, Args(("nodeId", "ffffffffffff"), ("under", "top")), _e.Cl)));
		Assert.Equal("Session for 'under' not found: ffffffffffff", await ErrorOf(() => _e.Call(Tool, Args(("nodeId", target.NodeId), ("under", "ffffffffffff")), _e.Cl)));

		// An ambiguous prefix: two sessions whose ids share six characters.
		var a = Top("A", Sonnet);
		var b = Top("B", Sonnet);
		a.NodeId = "abcdef0000000000000000000000000a";
		b.NodeId = "abcdef0000000000000000000000000b";
		Assert.StartsWith("Session id 'abcdef' matches 2 sessions", await ErrorOf(() => _e.Call(Tool, Args(("nodeId", "abcdef"), ("under", "top")), _e.Cl)));
		AssertUnchanged(target, null, 0, Sonnet);
	}

	[Fact]
	public async Task MoveSession_RefusalOrder()
	{
		var worker = _e.AddWorker(_e.Cl, "W", Opus);
		var below  = _e.ClS;

		// 1 before everything: a worker caller with missing arguments.
		Assert.Equal(Constants.MoveSession.WorkerCallerText, await ErrorOf(() => _e.Call(Tool, Args(), worker)));
		// 2 before 3: a Sonnet caller with missing arguments.
		Assert.StartsWith("move_session needs", await ErrorOf(() => _e.Call(Tool, Args(), below)));
		// 3 before 4: the caller itself under an unknown session.
		Assert.StartsWith("Session for 'under' not found", await ErrorOf(() => _e.Call(Tool, Args(("nodeId", _e.Cl.NodeId), ("under", "ffffffffffff")), _e.Cl)));

		// 4 before 5: the caller has a worker (worker W) and moves itself.
		Assert.Equal(Constants.MoveSession.SelfText, await MoveError(_e.Cl, _e.Cl, "top"));

		// 5 before 6: a target with a worker, moved under itself.
		var sup = Top("Sup", Sonnet);
		_e.AddWorker(sup, "SW", Haiku);
		Assert.StartsWith("'Sup' has 1 worker(s)", await MoveError(_e.Cl, sup, sup.NodeId));

		// 6 before 7: under itself, with an open Focus item.
		var asker = Top("Asker", Sonnet);
		_e.Attention.Post(asker, [new AttentionPostRequestModel { Kind = AttentionKind.Ask, Title = "Q", Body = "b" }]);
		Assert.Equal(Constants.MoveSession.UnderItselfText, await MoveError(_e.Cl, asker, asker.NodeId));

		// 7 before 8: an open Focus item with the model 'default'.
		Assert.StartsWith("'Asker' has 1 open Focus item(s)", await MoveError(_e.Cl, asker, _e.Cl.NodeId, "default"));

		// 8 before 9: a busy target with the model 'default'.
		var busy = Top("Busy", Sonnet);
		var turnLock = _e.Turns.GetTurnLock(busy.NodeId);
		Assert.True(turnLock.Wait(0));
		try
		{
			Assert.Equal(Constants.MoveSession.DefaultModelText, await MoveError(_e.Cl, busy, _e.Cl.NodeId, "default"));
			Assert.StartsWith("'Busy' is busy", await MoveError(_e.Cl, busy, _e.Cl.NodeId));
		}
		finally
		{
			turnLock.Release();
		}
	}

	// ---- TC.15.11 ----

	[Fact]
	public async Task MoveSession_Demote_WithSonnetModel_StoredAndReported()
	{
		var target = Top("T", Opus);

		var text = TextOf(await Move(_e.Cl, target, _e.Cl.NodeId, Sonnet));

		Assert.Equal($"Moved 'T' ({target.NodeId}): now a worker of 'Cl' ({_e.Cl.NodeId}), depth 1. Model set to '{Sonnet}'.", text);
		Assert.Equal(Sonnet, target.ModelId);
	}

	[Fact]
	public async Task MoveSession_Demote_NoModel_CurrentModelCheckedAgainstNewSupervisor()
	{
		var target = Top("T", Fable);

		Assert.Equal($"Tier violation: a Opus session cannot spawn a Fable worker. Caller model: '{Opus}', requested: '{Fable}'.", await MoveError(_e.Cl, target, _e.Cl.NodeId));
		AssertUnchanged(target, null, 0, Fable);

		await Move(_e.Cl, target, _e.Cl.NodeId, Sonnet);
		Assert.Equal(Sonnet, target.ModelId);
		Assert.Equal(_e.Cl.NodeId, target.SupervisorNodeId);
	}

	[Fact]
	public async Task MoveSession_Demote_UnderOtherSupervisor_ReachAndTierOfThatSupervisor()
	{
		// The reach table of that supervisor: a Claude session under a GPT supervisor is refused by the domain, though the Opus caller could have it.
		var claude = Top("T", Sonnet);
		Assert.StartsWith("Not allowed: a session on 'gpt-x-astra'", await MoveError(_e.Cl, claude, _e.Gp.NodeId));
		AssertUnchanged(claude, null, 0, Sonnet);

		// The tier of that supervisor: an Opus session under a Sonnet supervisor.
		var sonnetSup = Top("SonnetSup", Sonnet);
		var opus      = Top("O", Opus);
		Assert.Equal($"Tier violation: a Sonnet session cannot spawn a Opus worker. Caller model: '{Sonnet}', requested: '{Opus}'.", await MoveError(_e.Cl, opus, sonnetSup.NodeId));
		AssertUnchanged(opus, null, 0, Opus);

		// A local model needs availability.
		var local = Top("L", Qwen);
		_e.F.Ollama.Answers = false;
		_e.F.Clock.Advance(TimeSpan.FromSeconds(Constants.Ollama.AvailabilityMaxAgeSeconds + 1));
		Assert.StartsWith($"Local model '{Qwen}' is not available", await MoveError(_e.Cl, local, _e.Cl.NodeId));
		AssertUnchanged(local, null, 0, Qwen);

		_e.F.Ollama.Answers = true;
		_e.F.Clock.Advance(TimeSpan.FromSeconds(Constants.Ollama.AvailabilityMaxAgeSeconds + 1));
		await Move(_e.Cl, local, _e.Cl.NodeId);
		Assert.Equal(_e.Cl.NodeId, local.SupervisorNodeId);
	}

	[Fact]
	public async Task MoveSession_Demote_ModelAboveCallerTier_Refused()
	{
		var fableSup = Top("FableSup", Fable);
		var target   = Top("T", Sonnet);

		// The Fable supervisor covers the model, the Opus caller does not (FR.16.2).
		Assert.Equal($"Tier violation: a Opus session cannot spawn a Fable worker. Caller model: '{Opus}', requested: '{Fable}'.", await MoveError(_e.Cl, target, fableSup.NodeId, Fable));
		AssertUnchanged(target, null, 0, Sonnet);
	}

	[Fact]
	public async Task MoveSession_Promote_WithOpusModel_TierOfCaller()
	{
		var worker = _e.AddWorker(_e.Cl, "W", Sonnet);

		await Move(_e.Cl, worker, "top", Opus);
		Assert.Equal(Opus, worker.ModelId);
		Assert.Null(worker.SupervisorNodeId);

		var other = _e.AddWorker(_e.Cl, "W2", Sonnet);
		Assert.Equal($"Tier violation: a Opus session cannot create a Fable session. Caller model: '{Opus}', requested: '{Fable}'.", await MoveError(_e.Cl, other, "top", Fable));
		AssertUnchanged(other, _e.Cl.NodeId, 1, Sonnet);

		// No reach check: a GPT model for a Claude caller, at or below its tier (the reach table refuses Claude to GPT for a worker).
		var gptWorker = _e.AddWorker(_e.Cl, "G", "gpt-x-luna");
		gptWorker.EngineId = Constants.SessionEngines.Codex;
		await Move(_e.Cl, gptWorker, "top", "gpt-x-sol");
		Assert.Equal("gpt-x-sol", gptWorker.ModelId);
		Assert.Null(gptWorker.SupervisorNodeId);
	}

	[Theory]
	[InlineData("default")]
	[InlineData("Default")]
	public async Task MoveSession_DefaultModel_Refused(string model)
	{
		var target = Top("T", Sonnet);
		var worker = _e.AddWorker(_e.Cl, "W", Sonnet);

		Assert.Equal(Constants.MoveSession.DefaultModelText, await MoveError(_e.Cl, target, _e.Cl.NodeId, model));
		Assert.Equal(Constants.MoveSession.DefaultModelText, await MoveError(_e.Cl, worker, "top", model));
		AssertUnchanged(target, null, 0, Sonnet);
		AssertUnchanged(worker, _e.Cl.NodeId, 1, Sonnet);
	}

	[Fact]
	public async Task MoveSession_UnknownModel_Refused()
	{
		var target = Top("T", Sonnet);

		Assert.StartsWith("Unknown model 'no-such-model'", await MoveError(_e.Cl, target, _e.Cl.NodeId, "no-such-model"));
		Assert.False(string.IsNullOrEmpty(await MoveError(_e.Cl, target, _e.Cl.NodeId, "gpt-x-nope")));   // GPT-looking, not in the GPT catalog
		Assert.False(string.IsNullOrEmpty(await MoveError(_e.Cl, target, "top", "api:no-such")));         // not in the API registry
		AssertUnchanged(target, null, 0, Sonnet);
	}

	[Fact]
	public async Task MoveSession_EngineCrossing_Refused()
	{
		var claude = Top("C", Sonnet);
		var gpt    = Top("G", "gpt-x-luna");
		gpt.EngineId = Constants.SessionEngines.Codex;

		Assert.Contains("cannot take 'gpt-x-sol'", await MoveError(_e.Cl, claude, "top", "gpt-x-sol"));
		Assert.Contains("cannot take 'claude-opus-5-5'", await MoveError(_e.Cl, gpt, "top", Opus));
		Assert.Contains("cannot take 'api:deepseek-flash'", await MoveError(_e.Cl, gpt, _e.Cl.NodeId, "api:deepseek-flash"));
		Assert.Null(claude.EngineId);
		Assert.Equal(Constants.SessionEngines.Codex, gpt.EngineId);
		AssertUnchanged(claude, null, 0, Sonnet);
		AssertUnchanged(gpt, null, 0, "gpt-x-luna");

		// Claude to API and Claude to local stay on the Claude engine.
		await Move(_e.Cl, claude, _e.Cl.NodeId);   // make it a worker first, then promote with the new models
		await Move(_e.Cl, claude, "top", "api:deepseek-flash");
		Assert.Equal("api:deepseek-flash", claude.ModelId);
		await Move(_e.Cl, claude, _e.Cl.NodeId);
		await Move(_e.Cl, claude, "top", Qwen);
		Assert.Equal(Qwen, claude.ModelId);
		Assert.Null(claude.EngineId);

		// GPT to GPT is the same engine.
		await Move(_e.Cl, gpt, "top", "gpt-x-terra");
		Assert.Equal("gpt-x-terra", gpt.ModelId);
		Assert.Equal(Constants.SessionEngines.Codex, gpt.EngineId);
	}

	[Fact]
	public async Task MoveSession_PromoteDepth2Worker_FieldsReset()
	{
		var mid    = _e.AddWorker(_e.Cl, "Mid", Sonnet);
		var worker = _e.AddWorker(mid, "Deep", Sonnet);
		Assert.Equal(2, worker.OrchestrationDepth);

		var text = TextOf(await Move(_e.Cl, worker, "top"));

		Assert.Equal($"Moved 'Deep' ({worker.NodeId}): now a top-level session.", text);
		Assert.Null(worker.SupervisorNodeId);
		Assert.Equal(0, worker.OrchestrationDepth);
		AssertUnchanged(mid, _e.Cl.NodeId, 1, Sonnet);
	}

	[Fact]
	public async Task MoveSession_GptSessionUnderGptSupervisor_NoModel_Allowed()
	{
		var gpt = Top("G", "gpt-x-luna");
		gpt.EngineId = Constants.SessionEngines.Codex;

		var text = TextOf(await Move(_e.Cl, gpt, _e.Gp.NodeId));

		Assert.Equal($"Moved 'G' ({gpt.NodeId}): now a worker of 'Gp' ({_e.Gp.NodeId}), depth 1.", text);
		Assert.Equal(_e.Gp.NodeId, gpt.SupervisorNodeId);
		Assert.Equal("gpt-x-luna", gpt.ModelId);
		Assert.Equal(Constants.SessionEngines.Codex, gpt.EngineId);
	}

	[Fact]
	public async Task MoveSession_RunningTarget_Refused_WithoutTakingTheLock()
	{
		var target = Top("T", Sonnet);
		_e.Registry.SetSessionRunning(target.NodeId, true);   // the early IsSessionRunning return
		try
		{
			Assert.Equal("'T' is busy; stop it or wait for its turn to finish.", await MoveError(_e.Cl, target, _e.Cl.NodeId));
			AssertUnchanged(target, null, 0, Sonnet);
			Assert.Empty(_e.Files.Appended);
		}
		finally
		{
			_e.Registry.SetSessionRunning(target.NodeId, false);
		}

		var turnLock = _e.Turns.GetTurnLock(target.NodeId);
		Assert.True(turnLock.Wait(0), "the lock was never taken");
		turnLock.Release();

		await Move(_e.Cl, target, _e.Cl.NodeId);
		Assert.Equal(_e.Cl.NodeId, target.SupervisorNodeId);
	}

	[Fact]
	public async Task MoveSession_SessionGotAWorkerBeforeTheApply_RefusedByTheRegistryRecheck()
	{
		var target = Top("T", Sonnet);
		// A spawn lands between the tool's early checks and its apply step: the turn lock is asked for in between.
		_e.Turns.OnGetTurnLock = id =>
		{
			if (id == target.NodeId)
				_e.AddWorker(target, "Late", Haiku);
		};

		Assert.Equal("'T' has 1 worker(s); only a session without workers can be moved.", await MoveError(_e.Cl, target, _e.Cl.NodeId));

		_e.Turns.OnGetTurnLock = null;
		AssertUnchanged(target, null, 0, Sonnet);
		Assert.Empty(_e.Files.Appended);
		var turnLock = _e.Turns.GetTurnLock(target.NodeId);
		Assert.True(turnLock.Wait(0), "the lock is released after the refusal");
		turnLock.Release();
	}

	[Fact]
	public async Task MoveSession_SupervisorDeeperBeforeTheApply_RefusedByTheRegistryRecheck()
	{
		var supervisor = Top("Sup", Sonnet);
		var target     = Top("T", Sonnet);
		_e.Turns.OnGetTurnLock = id =>
		{
			if (id == target.NodeId)
				supervisor.OrchestrationDepth = Constants.Agent.MaxOrchestrationDepth;   // it was moved deep meanwhile
		};

		Assert.Equal("Orchestration depth limit exceeded (max 5). This session is at depth 5.", await MoveError(_e.Cl, target, supervisor.NodeId));

		_e.Turns.OnGetTurnLock = null;
		AssertUnchanged(target, null, 0, Sonnet);
		Assert.Empty(_e.Files.Appended);
	}

	// ---- TC.15.12 ----

	[Fact]
	public async Task MoveSession_Events()
	{
		var target = Top("T", Sonnet);
		_tree.Clear();
		_settingsEvents.Clear();

		await Move(_e.Cl, target, _e.Cl.NodeId);

		Assert.Equal([TreeChangeKind.SettingsModified, TreeChangeKind.DaemonMutation], _tree.Select(t => t.Kind));
		Assert.Empty(_settingsEvents);

		_tree.Clear();
		await Move(_e.Cl, target, "top", Opus);

		Assert.Equal([TreeChangeKind.SettingsModified, TreeChangeKind.DaemonMutation], _tree.Select(t => t.Kind));
		Assert.Equal([target.NodeId], _settingsEvents);
	}

	[Fact]
	public async Task MoveSession_SystemEntries()
	{
		var sup1   = Top("Sup1", Sonnet);
		var sup2   = Top("Sup2", Sonnet);
		var target = _e.AddWorker(sup1, "T", Sonnet);

		// Neither supervisor is the caller: all three files get a line.
		await Move(_e.Cl, target, sup2.NodeId, Haiku);

		Assert.Equal([$"[Moved] now a worker of 'Sup2' ({ShortOf(sup2)}), by 'Cl'; model set to '{Haiku}'"], EntriesOf(target));
		Assert.Equal([$"[Moved] 'T' ({ShortOf(target)}) is now your worker, by 'Cl'"], EntriesOf(sup2));
		Assert.Equal([$"[Moved] 'T' ({ShortOf(target)}) is no longer your worker, by 'Cl'"], EntriesOf(sup1));
		Assert.Empty(EntriesOf(_e.Cl));
		Assert.All(_e.Files.Appended, a => Assert.Equal("SYSTEM", a.Role));

		// The new supervisor is the caller, the old one is not: the moved session and the old supervisor.
		_e.Files.Appended.Clear();
		await Move(_e.Cl, target, _e.Cl.NodeId);
		Assert.Equal([$"[Moved] now a worker of 'Cl' ({ShortOf(_e.Cl)}), by 'Cl'"], EntriesOf(target));
		Assert.Equal([$"[Moved] 'T' ({ShortOf(target)}) is no longer your worker, by 'Cl'"], EntriesOf(sup2));
		Assert.Empty(EntriesOf(sup1));
		Assert.Empty(EntriesOf(_e.Cl));

		// To the top, from a worker of the caller: the moved session only.
		_e.Files.Appended.Clear();
		await Move(_e.Cl, target, "top");
		Assert.Equal(["[Moved] now a top-level session, by 'Cl'"], EntriesOf(target));
		Assert.Single(_e.Files.Appended);

		// To the top, from another supervisor: the old supervisor hears of it too.
		await Move(_e.Cl, target, sup1.NodeId);
		_e.Files.Appended.Clear();
		await Move(_e.Cl, target, "top", Opus);
		Assert.Equal([$"[Moved] now a top-level session, by 'Cl'; model set to '{Opus}'"], EntriesOf(target));
		Assert.Equal([$"[Moved] 'T' ({ShortOf(target)}) is no longer your worker, by 'Cl'"], EntriesOf(sup1));
	}

	[Fact]
	public async Task MoveSession_Promoted_NowTopLevelEverywhere()
	{
		var worker = _e.AddWorker(_e.Cl, "W", Sonnet);
		var short8 = ShortOf(worker);

		// Before: the worker nests under the caller everywhere.
		var rowsBefore = await SnapshotRows();
		Assert.DoesNotContain(worker.NodeId, rowsBefore.Keys);
		Assert.Equal(1, rowsBefore[_e.Cl.NodeId]);
		Assert.Equal([worker.NodeId], await WorkersRpc(_e.Cl));
		var rowBefore = (await ListLines(_e.Cl)).Single(l => l.TrimStart().StartsWith(short8));
		Assert.True(rowBefore.Length > rowBefore.TrimStart().Length, "the worker row is indented under its supervisor");

		await Move(_e.Cl, worker, "top");

		// tree.snapshot: a top-level row, and the old supervisor has no worker left; tree.workers is empty.
		var rows = await SnapshotRows();
		Assert.Contains(worker.NodeId, rows.Keys);
		Assert.Equal(0, rows[worker.NodeId]);
		Assert.Equal(0, rows[_e.Cl.NodeId]);
		Assert.Empty(await WorkersRpc(_e.Cl));

		// list_sessions: the row is not indented and carries no "worker of" flag; the caller line of the session itself says top-level.
		var row = (await ListLines(_e.Cl)).Single(l => l.TrimStart().StartsWith(short8));
		Assert.Equal(row.TrimStart().Length, row.Length);
		Assert.DoesNotContain("worker of", row);
		var you = (await ListLines(worker)).Single(l => l.StartsWith("You: ", StringComparison.Ordinal));
		Assert.Contains("top-level session in", you);
		Assert.DoesNotContain("worker (depth", you);

		// create_session and post_attention from it are accepted.
		var before  = _e.Count;
		var created = TextOf(await _e.Call("create_session", Args(("name", "Made by W")), worker));
		Assert.StartsWith("Session 'Made by W' created", created);
		Assert.Equal(before + 1, _e.Count);

		var posted = TextOf(await _e.Call("post_attention", Args(("items", new JsonArray(new JsonObject { ["kind"] = "todo", ["title"] = "Do it" }))), worker));
		Assert.DoesNotContain("Not posted", posted);
		Assert.Single(_e.Attention.GetItems(worker.NodeId));
	}

	[Fact]
	public async Task MoveSession_Demoted_NowWorkerEverywhere()
	{
		var oldSup = Top("OldSup", Sonnet);
		var newSup = Top("NewSup", Sonnet);
		var target = Top("T", Sonnet);
		var short8 = ShortOf(target);
		await Move(_e.Cl, target, oldSup.NodeId);
		Assert.Equal([target.NodeId], await WorkersRpc(oldSup));

		await Move(_e.Cl, target, newSup.NodeId);

		// tree.snapshot: no top-level row for it, the new supervisor counts it and the old one does not; tree.workers agrees.
		var rows = await SnapshotRows();
		Assert.DoesNotContain(target.NodeId, rows.Keys);
		Assert.Equal(1, rows[newSup.NodeId]);
		Assert.Equal(0, rows[oldSup.NodeId]);
		Assert.Equal([target.NodeId], await WorkersRpc(newSup));
		Assert.Empty(await WorkersRpc(oldSup));

		// list_sessions: the caller line of the session itself says worker, depth 1, of its new supervisor.
		var you = (await ListLines(target)).Single(l => l.StartsWith("You: ", StringComparison.Ordinal));
		Assert.Contains($"worker (depth 1) of {ShortOf(newSup)}", you);

		var posted = TextOf(await _e.Call("post_attention", Args(("items", new JsonArray(new JsonObject { ["kind"] = "todo", ["title"] = "Do it" }))), target));
		Assert.Equal(Constants.Attention.WorkerRefusalText, posted);
		Assert.Empty(_e.Attention.GetItems(target.NodeId));
	}

	[Fact]
	public async Task MoveSession_ScheduleNotifiesNewSupervisor()
	{
		var oldSup = Top("OldSup", Sonnet);
		var newSup = Top("NewSup", Sonnet);
		var target = Top("T", Sonnet);
		await Move(_e.Cl, target, oldSup.NodeId);
		await Move(_e.Cl, target, newSup.NodeId);

		var turns = new FakeTurnService
		{
			Result = new TurnResultModel(string.Empty, null, IsError: true, ErrorMessage: "refused", Refused: true),
		};
		var scheduler = new SchedulerService(_e.F.Settings, turns, _e.Registry);
		_e.F.Settings.Settings.Schedules.Add(new ScheduleModel
		{
			ScheduleId = "due", TargetNodeId = target.NodeId, Kind = ScheduleKind.At,
			FireAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5), Prompt = "do something", MissedFirePolicy = MissedFirePolicy.FireOnce,
		});

		try
		{
			scheduler.Start();
			// The note is either still a pending mailbox delivery or, once polled, the prompt of the supervisor's turn.
			var deadline = DateTime.UtcNow.AddSeconds(5);
			var toNew = false;
			var toOld = false;
			while (DateTime.UtcNow < deadline && !toNew)
			{
				await Task.Delay(25);
				toNew = _e.F.Settings.Settings.Schedules.ToList().Any(s => s.IsMailboxDelivery && s.TargetNodeId == newSup.NodeId)
				        || turns.Calls.ToList().Any(c => c.nodeId == newSup.NodeId);
			}

			toOld = _e.F.Settings.Settings.Schedules.ToList().Any(s => s.IsMailboxDelivery && s.TargetNodeId == oldSup.NodeId)
			        || turns.Calls.ToList().Any(c => c.nodeId == oldSup.NodeId);
			Assert.True(toNew, "the new supervisor is notified");
			Assert.False(toOld, "the old supervisor is not");
		}
		finally
		{
			scheduler.Stop();
		}
	}

	// ---- TC.15.13 ----

	[Fact]
	public void OrchestrationSkill_AndNoWorkflowTool_NameMoveSession()
	{
		Assert.Contains("`mcp__cmx__move_session`", Constants.Instructions.NoWorkflowTool);
		Assert.Contains("`mcp__cmx__move_session`", Constants.Instructions.Codex.Orchestration);

		foreach (var skill in new[] { Constants.Agent.OrchestrationSkillMarkdown, Constants.Agent.CodexOrchestrationSkillMarkdown })
		{
			var text       = skill.Replace("\r\n", "\n");
			var supervisor = text.IndexOf("## As a supervisor", StringComparison.Ordinal);
			var moving     = text.IndexOf("`move_session nodeId=<id> under=<session id>`", StringComparison.Ordinal);
			var worker     = text.IndexOf("## As a worker", StringComparison.Ordinal);
			var refusal    = text.IndexOf("- Do not call `notify_user`, `post_attention`, `create_session` or `move_session`", StringComparison.Ordinal);

			Assert.True(supervisor >= 0 && moving > supervisor && moving < worker, "the supervisor section names move_session");
			Assert.True(refusal > worker, "the worker section lists move_session among the tools a worker does not call");
		}
	}
}
