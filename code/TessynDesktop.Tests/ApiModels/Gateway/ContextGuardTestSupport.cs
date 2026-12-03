using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Gateway;

/// <summary>Records the SYSTEM notices the gateway posts (FR.34.34, FR.34.35).</summary>
internal sealed class RecordingSessionNotices : IApiModelSessionNotices
{
	private readonly ConcurrentQueue<(string NodeId, string Text)> _posted = new();

	public IReadOnlyList<(string NodeId, string Text)> Posted => _posted.ToArray();

	public void Post(string nodeId, string text) => _posted.Enqueue((nodeId, text));
}

/// <summary>Request bodies the way the CLI sends a long session: whole exchanges with tool calls (FR.34.34).</summary>
internal static class GuardBodies
{
	/// <summary>
	/// A history of <paramref name="exchanges"/> finished exchanges (user question, assistant text + tool_use, user tool_result, assistant text),
	/// then the current exchange: a fresh user question, an assistant tool_use and its tool_result. Each tool result and assistant text carries
	/// <paramref name="bigChars"/> characters.
	/// </summary>
	public static JsonObject History(string model, int exchanges, int bigChars, string currentQuestion = "current question", JsonArray? tools = null)
	{
		var big = new string('x', bigChars);
		var messages = new JsonArray
		{
			new JsonObject { ["role"] = "user", ["content"] = "<system-reminder>session context</system-reminder> first question" },
		};

		for (var k = 0; k < exchanges; k++)
		{
			messages.Add(Assistant($"toolu_{k}", big));
			messages.Add(ToolResult($"toolu_{k}", big));
			messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = new JsonArray { Text($"answer {k}") } });
			messages.Add(new JsonObject { ["role"] = "user", ["content"] = new JsonArray { Text(k == exchanges - 1 ? currentQuestion : $"question {k + 1}") } });
		}

		messages.Add(Assistant("toolu_cur", "short"));
		messages.Add(ToolResult("toolu_cur", "short result"));

		var body = new JsonObject
		{
			["model"] = model,
			["max_tokens"] = 64,
			["stream"] = false,
			["system"] = new JsonArray { Text("You are Claude Code.") },
			["messages"] = messages,
		};
		if (tools != null)
			body["tools"] = tools.DeepClone();
		return body;
	}

	/// <summary>One more tool round of the current exchange (the next request of the same turn).</summary>
	public static JsonObject NextToolRound(JsonObject body, string id)
	{
		var next = (JsonObject)body.DeepClone();
		var messages = next["messages"]!.AsArray();
		messages.Add(Assistant(id, "short"));
		messages.Add(ToolResult(id, "short result"));
		return next;
	}

	/// <summary>The next turn: the assistant answers and the User asks something new.</summary>
	public static JsonObject NextTurn(JsonObject body, string question)
	{
		var next = (JsonObject)body.DeepClone();
		var messages = next["messages"]!.AsArray();
		messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = new JsonArray { Text("done") } });
		messages.Add(new JsonObject { ["role"] = "user", ["content"] = new JsonArray { Text(question) } });
		return next;
	}

	/// <summary><paramref name="count"/> tool definitions with <paramref name="descriptionChars"/>-character descriptions.</summary>
	public static JsonArray Tools(int count, int descriptionChars)
	{
		var tools = new JsonArray();
		for (var i = 0; i < count; i++)
			tools.Add(new JsonObject
			{
				["name"] = $"tool_{i}",
				["description"] = new string('d', descriptionChars),
				["input_schema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() },
			});
		return tools;
	}

	private static JsonObject Text(string text) => new() { ["type"] = "text", ["text"] = text };

	private static JsonObject Assistant(string id, string text) => new()
	{
		["role"] = "assistant",
		["content"] = new JsonArray
		{
			Text(text),
			new JsonObject { ["type"] = "tool_use", ["id"] = id, ["name"] = "Read", ["input"] = new JsonObject { ["file_path"] = "f.txt" } },
		},
	};

	private static JsonObject ToolResult(string id, string text) => new()
	{
		["role"] = "user",
		["content"] = new JsonArray { new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = id, ["content"] = text } },
	};

	/// <summary>Anthropic pairing: every tool_result answers a tool_use of the message before it, and every tool_use is answered in the next message.</summary>
	public static void AssertAnthropicPairing(JsonArray messages)
	{
		Assert.Equal("user", (string)messages[0]!["role"]!);
		for (var i = 0; i < messages.Count; i++)
		{
			var blocks = messages[i]!["content"] as JsonArray ?? [];
			foreach (var use in blocks.Where(b => (string?)b!["type"] == "tool_use"))
			{
				Assert.True(i + 1 < messages.Count, "a tool_use is the last message");
				var answers = messages[i + 1]!["content"] as JsonArray ?? [];
				Assert.Contains(answers, b => (string?)b!["type"] == "tool_result" && (string?)b["tool_use_id"] == (string?)use!["id"]);
			}

			foreach (var result in blocks.Where(b => (string?)b!["type"] == "tool_result"))
			{
				Assert.True(i > 0, "a tool_result opens the history");
				var asked = messages[i - 1]!["content"] as JsonArray ?? [];
				Assert.Contains(asked, b => (string?)b!["type"] == "tool_use" && (string?)b["id"] == (string?)result!["tool_use_id"]);
			}
		}
	}

	/// <summary>Chat Completions pairing: every tool message answers a tool_calls id before it, and every tool call is answered.</summary>
	public static void AssertOpenAiPairing(JsonArray messages)
	{
		var open = new HashSet<string>();
		foreach (var message in messages)
		{
			var role = (string)message!["role"]!;
			if (role == "assistant" && message["tool_calls"] is JsonArray calls)
				foreach (var call in calls)
					open.Add((string)call!["id"]!);
			if (role == "tool")
				Assert.True(open.Remove((string)message["tool_call_id"]!), "an orphaned tool message");
		}

		Assert.Empty(open);
	}

	public static int MessageCount(JsonNode body) => body["messages"]!.AsArray().Count;
}
