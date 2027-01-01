using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>
/// ISSUE.021: requests are served on the daemon's UI thread, so the methods that need the activity of many sessions must not read it
/// there while the cache is cold.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class RemoteActivityThreadTests : IDisposable
{
	private readonly RemoteTreeTestEnv _env = new();

	public void Dispose() => _env.Dispose();

	[Theory]
	[InlineData("tree.snapshot", "{}")]
	[InlineData("tree.workers", """{"supervisorId":"$TOP"}""")]
	[InlineData("tree.search", """{"query":"visual studio code"}""")]
	[InlineData("recent.list", "{}")]
	[InlineData("tags.search", """{"text":"","scopeNodeId":null,"selected":[]}""")]
	public async Task SessionActivityIsNeverReadColdOnTheCallersThread(string method, string parameters)
	{
		var dir = _env.AddDirectory("proj");
		var top = _env.AddSession(dir, "Top", externalId: "ext-top");
		_env.AddSession(dir, "Worker", supervisorNodeId: top.NodeId);
		_env.Index.ScoresResult = [new SessionSearchScoreModel { ExternalId = "ext-top", StrictMatchCount = 1, LooseMatchCount = 1 }];
		_env.Tags.TagsByNode[top.NodeId] = [new SessionTagModel { Kind = SessionTagKind.LinearIssue, Key = "HSE-1", Label = "HSE-1" }];

		// A thread of its own stands for the UI thread; it stays alive until the end, so its id cannot be given to a pool thread.
		var started = new TaskCompletionSource<Task<JsonNode>>();
		using var done = new ManualResetEventSlim();
		var caller = new Thread(() =>
		{
			started.SetResult(CallAsync());
			done.Wait();
		}) { IsBackground = true };
		caller.Start();
		try
		{
			await await started.Task;

			Assert.NotEmpty(_env.Activity.CallerThreadIds);
			Assert.DoesNotContain(caller.ManagedThreadId, _env.Activity.CallerThreadIds);
		}
		finally
		{
			done.Set();
			caller.Join(); // the event must not be disposed before this thread has waited on it: that crashed the test host
		}

		async Task<JsonNode> CallAsync() => await _env.CallAsync(method, parameters.Replace("$TOP", top.NodeId));
	}
}
