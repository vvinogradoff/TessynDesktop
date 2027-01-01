using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Tessyn.Web.E2E.Tests.Harness;
using TessynDesktop.Services;

namespace Tessyn.Web.E2E.Tests;

/// <summary>Two real desktops behind one server, one per account: each works as usual and nothing crosses (FR.38.21).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class StackTwoAccountsTests
{
	private sealed record Side(string Marker, DaemonHarness Daemon, HttpClient Browser, SseClient Events, string NodeId, List<string> Answers);

	private static JsonNode P(string json) => JsonNode.Parse(json)!;

	/// <summary>Gives a daemon a session, a message and a Focus item whose texts no other daemon has.</summary>
	private static async Task<Side> PrepareAsync(string marker, DaemonHarness daemon, HttpClient browser)
	{
		var registry = daemon.Registry;
		var node = registry.AddSession(registry.FindDirectoryByNodeId(daemon.Seed.BetaDirectoryId)!, marker + " session");
		daemon.Files.AppendMessage(node.FileName, "USER", marker + " question");
		daemon.Files.AppendMessage(node.FileName, "ASSISTANT", marker + " answer");
		daemon.Attention.Post(node, [new() { Kind = TessynDesktop.Models.AttentionKind.Todo, Title = marker + " todo", Body = marker + " body" }]);
		daemon.Process.Reply = _ => marker + " reply";
		var events = await SseClient.OpenAsync(browser, "/api/events");
		await events.WaitForMethodAsync("link.status");
		return new Side(marker, daemon, browser, events, node.NodeId, []);
	}

	private static async Task<JsonNode> CallAsync(WebStack stack, Side side, string method, string @params = "{}")
	{
		var response = await stack.RpcRawAsync(side.Browser, method, P(@params));
		side.Answers.Add(response.ToJsonString());
		return response;
	}

	private static async Task UseAsync(WebStack stack, Side side)
	{
		var snapshot = await CallAsync(stack, side, "tree.snapshot");
		Assert.Contains(side.Marker + " session", snapshot.ToJsonString(), StringComparison.Ordinal);
		await CallAsync(stack, side, "recent.list");
		await CallAsync(stack, side, "tags.search", """{"text":"","selected":[]}""");
		await CallAsync(stack, side, "attention.list", $$"""{"nodeId":"{{side.NodeId}}"}""");

		var send = await CallAsync(stack, side, "session.send", $$"""{"nodeId":"{{side.NodeId}}","text":"{{side.Marker}} sent from the phone"}""");
		Assert.True(send["result"]!["accepted"]!.GetValue<bool>());
		await side.Events.WaitForMethodAsync("turn.completed");
		var entries = await CallAsync(stack, side, "session.entries", $$"""{"nodeId":"{{side.NodeId}}","limit":50}""");
		Assert.Contains(side.Marker + " reply", entries.ToJsonString(), StringComparison.Ordinal);

		using var form = new MultipartFormDataContent
		{
			{ new StringContent(side.NodeId), "nodeId" },
			{ new ByteArrayContent(Encoding.UTF8.GetBytes(side.Marker + " file content")), "file", side.Marker + ".txt" },
		};
		using var upload = await side.Browser.PostAsync("/api/attachments", form);
		Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
		var stored = (await upload.Content.ReadFromJsonAsync<JsonNode>())!;
		side.Answers.Add(stored.ToJsonString());
		Assert.Equal(side.Marker + " file content", await File.ReadAllTextAsync(stored["path"]!.GetValue<string>()));
		Assert.StartsWith(side.Daemon.Root, stored["path"]!.GetValue<string>(), StringComparison.Ordinal);
		await CallAsync(stack, side, "attachment.list", $$"""{"nodeId":"{{side.NodeId}}"}""");
	}

	/// <summary>Asks for the other account's session by its id; the answers must not hold anything of it.</summary>
	private static async Task ProbeAsync(WebStack stack, Side side, Side other)
	{
		foreach (var method in new[] { "session.get", "session.entries", "attention.list", "attachment.list" })
			await CallAsync(stack, side, method, $$"""{"nodeId":"{{other.NodeId}}"}""");

		var send = await CallAsync(stack, side, "session.send", $$"""{"nodeId":"{{other.NodeId}}","text":"intruder"}""");
		Assert.NotNull(send["error"]);
		await CallAsync(stack, side, "tree.search", $$"""{"text":"{{other.Marker}}"}""");
	}

	private static void AssertNothingOf(Side other, Side side, bool probed)
	{
		var events = side.Events.History.Select(f => f.Data);
		// A probe names the other's id, so an error may repeat it; content must never show.
		var secrets = probed
			? new[] { other.Marker + " session", other.Marker + " question", other.Marker + " answer", other.Marker + " todo", other.Marker + " reply", other.Daemon.Root }
			: [other.Marker, other.NodeId, other.Daemon.Root.Replace("\\", "\\\\"), other.Daemon.Root];
		foreach (var text in side.Answers.Concat(events))
		{
			foreach (var secret in secrets)
				Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
		}
	}

	[Fact]
	public async Task TC_WA_50_Two_accounts_with_real_desktops_never_see_anything_of_each_other()
	{
		await using var stack = await WebStack.StartAsync();
		var second = await stack.AddDesktopAsync("second@example.test");
		var first = await PrepareAsync("kingfisher-first", stack.Daemon, await stack.LoginAsync());
		var other = await PrepareAsync("nuthatch-second", second.Daemon, await stack.LoginAsync(second.Account));
		await using var firstEvents = first.Events;
		await using var otherEvents = other.Events;

		await Task.WhenAll(UseAsync(stack, first), UseAsync(stack, other));

		AssertNothingOf(other, first, probed: false);
		AssertNothingOf(first, other, probed: false);

		await ProbeAsync(stack, first, other);
		await ProbeAsync(stack, other, first);

		AssertNothingOf(other, first, probed: true);
		AssertNothingOf(first, other, probed: true);
		Assert.DoesNotContain(first.Daemon.Process.Snapshot(), c => c.ToString().Contains("intruder", StringComparison.Ordinal));
		Assert.DoesNotContain(other.Daemon.Process.Snapshot(), c => c.ToString().Contains("intruder", StringComparison.Ordinal));
	}
}
