using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>Counts how often the idempotent relay methods really run.</summary>
internal sealed class CountingRpcModule : IRemoteRpcModule
{
	public int Sends;
	public int Replies;
	public int Reads;
	public TaskCompletionSource<bool>? SendGate;

	public void Register(TdcpMethodRegistry registry)
	{
		registry.Add(Constants.Remote.Methods.SessionSend, async (_, _) =>
		{
			var n = Interlocked.Increment(ref Sends);
			if (SendGate is not null)
				await SendGate.Task;

			return new CountedResult(n);
		}, remoteCallable: true);
		registry.AddSync(Constants.Remote.Methods.AttentionReply, _ => new CountedResult(Interlocked.Increment(ref Replies)), remoteCallable: true);
		registry.AddSync(Constants.Remote.Methods.SessionGet, _ => new CountedResult(Interlocked.Increment(ref Reads)), remoteCallable: true);
	}
}

internal sealed record CountedResult(int Run);

/// <summary>A retry of a mutating relay call (same request id) must never run a prompt twice.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class IdempotentDeliveryTests
{
	private readonly CountingRpcModule _module = new();
	private readonly TdcpDispatcher _dispatcher;

	public IdempotentDeliveryTests()
	{
		_dispatcher = new TdcpDispatcher([_module]);
	}

	private Task<JsonNode> Call(string method, int id, string? requestId, TdcpTransport transport = TdcpTransport.Relay, CancellationToken ct = default)
	{
		var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = $"r-{id}", ["method"] = method, ["params"] = new JsonObject { ["nodeId"] = "n1" } };
		if (requestId is not null)
			request["requestId"] = requestId;

		return _dispatcher.HandleRequestAsync(request, transport, ct);
	}

	[Fact]
	public async Task A_duplicate_session_send_runs_once_and_answers_the_first_result_under_the_new_id()
	{
		var first = await Call(Constants.Remote.Methods.SessionSend, 1, "req-A");
		var second = await Call(Constants.Remote.Methods.SessionSend, 2, "req-A");

		Assert.Equal(1, _module.Sends);
		Assert.Equal(1, first["result"]!["run"]!.GetValue<int>());
		Assert.Equal(1, second["result"]!["run"]!.GetValue<int>());
		Assert.Equal("r-1", first["id"]!.GetValue<string>());
		Assert.Equal("r-2", second["id"]!.GetValue<string>());
	}

	[Fact]
	public async Task A_duplicate_attention_reply_runs_once()
	{
		await Call(Constants.Remote.Methods.AttentionReply, 1, "req-B");
		await Call(Constants.Remote.Methods.AttentionReply, 2, "req-B");
		await Call(Constants.Remote.Methods.AttentionReply, 3, "req-B");

		Assert.Equal(1, _module.Replies);
	}

	[Fact]
	public async Task A_repeat_that_arrives_while_the_first_still_runs_waits_for_it_instead_of_running_again()
	{
		_module.SendGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		var first = Call(Constants.Remote.Methods.SessionSend, 1, "req-C");
		var second = Call(Constants.Remote.Methods.SessionSend, 2, "req-C");
		await Task.Delay(50);
		Assert.False(first.IsCompleted);
		Assert.False(second.IsCompleted);

		_module.SendGate.SetResult(true);
		var results = await Task.WhenAll(first, second);

		Assert.Equal(1, _module.Sends);
		Assert.Equal("r-2", results[1]["id"]!.GetValue<string>());
		Assert.Equal(1, results[1]["result"]!["run"]!.GetValue<int>());
	}

	[Fact]
	public async Task Different_request_ids_each_run()
	{
		await Call(Constants.Remote.Methods.SessionSend, 1, "req-D1");
		await Call(Constants.Remote.Methods.SessionSend, 2, "req-D2");

		Assert.Equal(2, _module.Sends);
	}

	[Fact]
	public async Task The_same_id_on_another_method_is_a_different_call()
	{
		await Call(Constants.Remote.Methods.SessionSend, 1, "req-E");
		await Call(Constants.Remote.Methods.AttentionReply, 2, "req-E");

		Assert.Equal(1, _module.Sends);
		Assert.Equal(1, _module.Replies);
	}

	[Fact]
	public async Task A_call_without_an_id_a_read_and_a_loopback_call_are_never_deduplicated()
	{
		await Call(Constants.Remote.Methods.SessionSend, 1, null);
		await Call(Constants.Remote.Methods.SessionSend, 2, null);
		await Call(Constants.Remote.Methods.SessionGet, 3, "req-F");
		await Call(Constants.Remote.Methods.SessionGet, 4, "req-F");
		await Call(Constants.Remote.Methods.AttentionReply, 5, "req-F", TdcpTransport.Loopback);
		await Call(Constants.Remote.Methods.AttentionReply, 6, "req-F", TdcpTransport.Loopback);

		Assert.Equal(2, _module.Sends);
		Assert.Equal(2, _module.Reads);
		Assert.Equal(2, _module.Replies);
	}

	[Fact]
	public async Task A_run_cut_short_by_a_dropped_link_is_not_remembered_so_the_retry_runs_for_real()
	{
		using var dropped = new CancellationTokenSource();
		_module.SendGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		var first = Call(Constants.Remote.Methods.SessionSend, 1, "req-G", ct: dropped.Token);
		await Task.Delay(50);
		await dropped.CancelAsync();
		_module.SendGate.SetResult(true);
		await first;

		_module.SendGate = null;
		var retry = await Call(Constants.Remote.Methods.SessionSend, 2, "req-G");

		Assert.Equal(2, _module.Sends);
		Assert.Equal(2, retry["result"]!["run"]!.GetValue<int>());
	}

	[Fact]
	public async Task An_error_outcome_is_remembered_too()
	{
		var registry = new TdcpDispatcher([new FailingModule()]);
		var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = "r-1", ["method"] = Constants.Remote.Methods.SessionSend, ["requestId"] = "req-H", ["params"] = new JsonObject() };

		var first = await registry.HandleRequestAsync(request.DeepClone(), TdcpTransport.Relay, CancellationToken.None);
		var second = await registry.HandleRequestAsync(request.DeepClone(), TdcpTransport.Relay, CancellationToken.None);

		Assert.Equal("Session not found", first["error"]!["message"]!.GetValue<string>());
		Assert.Equal("Session not found", second["error"]!["message"]!.GetValue<string>());
		Assert.Equal(1, FailingModule.Runs);
	}

	private sealed class FailingModule : IRemoteRpcModule
	{
		public static int Runs;

		public void Register(TdcpMethodRegistry registry)
		{
			registry.AddSync(Constants.Remote.Methods.SessionSend, _ =>
			{
				Interlocked.Increment(ref Runs);
				throw new TdcpException("Session not found");
			}, remoteCallable: true);
		}
	}
}
