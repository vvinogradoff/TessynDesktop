using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services;
using TessynDesktop.Tests.Services.Stop;
using TessynDesktop.Tests.Services.Turns;
using Xunit;

namespace TessynDesktop.Tests.Contract;

/// <summary>TC.ST.01.9: the Stop and queue methods over a real <see cref="TdcpServer"/> (FR.12.38-FR.12.40).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class StopWireTests : IDisposable
{
	private readonly StopTestEnv _env = new();
	private readonly SessionEpochTracker _epochs;
	private readonly TdcpTestHost _host;
	private readonly SessionRpcModule _sessions;
	private readonly TurnRpcModule _turns;
	private readonly SessionQueueRpcModule _queue;

	public StopWireTests()
	{
		_epochs = new SessionEpochTracker(_env.Files);
		var models   = new FakeModelServiceForTurnService();
		var profiles = new FakeProfileServiceForTurnService();
		var labels   = new ProfileLabelService(profiles, _env.Settings);
		var options  = new TurnOptionsResolver(models, _env.Settings, labels);
		_sessions = new SessionRpcModule(_env.Registry, _env.Settings,
			new SessionStateBuilder(_env.Registry, _env.Router, _env.Attention, new FakeActivityService()), new StubTagService(), _env.Attention,
			new SessionEntryReader(_env.Files, _epochs), _epochs, models, labels, _env.Sends, options, _env.Turns, _env.Router, _env.Engine, stop: _env.Stop);
		_turns = new TurnRpcModule(_env.Registry, options, new TurnSettingsResolver(_env.Settings, _env.Turns, profiles, models, labels), _env.TurnSends,
			_env.Engine, _env.Turns, _env.Router, new SessionModelSettings(_env.Settings, models), _env.Stop);
		_queue = new SessionQueueRpcModule(_env.Registry, _env.Stop);
		_host  = new TdcpTestHost(new TdcpDispatcher([_sessions, _turns, _queue]), bus: _env.Bus.Inner);
	}

	public void Dispose()
	{
		_host.Dispose();
		_epochs.Dispose();
		_env.Dispose();
	}

	[Theory]
	[InlineData("turn.stop")]
	[InlineData("session.stop")]
	public async Task StopMethods_ReturnTheResultFields(string method)
	{
		var node = _env.Session("S");
		var running = await _env.Block(node);
		var queued = _env.Run(node, "queued");
		await _env.WaitQueued(node, 1);

		var result = (await _host.CallAsync(method, new JsonObject { ["nodeId"] = node.NodeId }))["result"]!;
		await Task.WhenAll(running, queued).Within();

		Assert.True(result["stopped"]!.GetValue<bool>());
		Assert.Equal(1, result["notSent"]!.GetValue<int>());
		Assert.Equal(0, result["held"]!.GetValue<int>());
		Assert.Equal(0, result["workersStopped"]!.GetValue<int>());
	}

	[Fact]
	public void QueueMethods_AreWebCallable()
	{
		var registry = new TdcpMethodRegistry();
		_queue.Register(registry);

		Assert.Equal(["session.queue.deliver", "session.queue.discard", "session.queue.get", "session.queue.remove", "session.queue.sendNow"],
			registry.Entries.Select(e => e.Name).Order(StringComparer.Ordinal));
		Assert.All(registry.Entries, e => Assert.True(e.RemoteCallable, e.Name));
	}

	[Fact]
	public async Task QueueMethods_AnswerWithTheirShapes_AndTheChangeEventArrivesOnTheStream()
	{
		var node = _env.Session("S");
		var running = await _env.Block(node);
		using var sse = await _host.OpenStreamAsync();
		var queued = _env.Run(node, "queued");
		await _env.WaitQueued(node, 1);

		SseTestFrame frame;
		do
			frame = await sse.NextAsync();
		while (frame.Method != "session.queue.changed");
		Assert.Equal(node.NodeId, frame.Params!["nodeId"]!.GetValue<string>());

		var queue = (await _host.CallAsync("session.queue.get", new JsonObject { ["nodeId"] = node.NodeId }))["result"]!;
		Assert.Equal(node.NodeId, queue["nodeId"]!.GetValue<string>());
		Assert.False(queue["onHold"]!.GetValue<bool>());
		Assert.Equal("interrupt", queue["sendNow"]!.GetValue<string>());
		var item = queue["items"]![0]!;
		Assert.Equal("queued", item["state"]!.GetValue<string>());
		Assert.Equal("web", item["source"]!.GetValue<string>());
		Assert.Equal("queued", item["firstLine"]!.GetValue<string>());
		Assert.NotNull(item["queuedAtUtc"]);
		var id = item["id"]!.GetValue<string>();

		JsonObject Args(string itemId) => new() { ["nodeId"] = node.NodeId, ["itemId"] = itemId };
		Assert.True((await _host.CallAsync("session.queue.remove", Args(id)))["result"]!["removed"]!.GetValue<bool>());
		await queued.Within();
		Assert.Equal("notFound", (await _host.CallAsync("session.queue.sendNow", Args(id)))["result"]!["outcome"]!.GetValue<string>());
		Assert.False((await _host.CallAsync("session.queue.deliver", Args(id)))["result"]!["released"]!.GetValue<bool>());
		Assert.False((await _host.CallAsync("session.queue.discard", Args(id)))["result"]!["discarded"]!.GetValue<bool>());

		_env.Process.Launches[0].Released.SetResult("done");
		await running.Within();
	}
}
