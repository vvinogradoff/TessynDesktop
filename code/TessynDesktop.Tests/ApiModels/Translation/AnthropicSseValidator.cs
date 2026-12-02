using System.Text.Json.Nodes;

namespace TessynDesktop.Tests.ApiModels.Translation;

/// <summary>
/// Grammar check for an Anthropic Messages SSE stream: exact event/data framing, event name equals data.type,
/// message_start first, sequential block indices, one block open at a time, deltas fit their block, exactly one
/// message_delta followed by message_stop (or a terminal error event), nothing after the terminal event.
/// </summary>
internal sealed class AnthropicSseValidator
{
	private static readonly HashSet<string> KnownTypes =
		["message_start", "content_block_start", "content_block_delta", "content_block_stop", "message_delta", "message_stop", "ping", "error"];

	/// <summary>Parses and validates a list of frames; throws <see cref="InvalidOperationException"/> on the first violation.</summary>
	public List<AnthropicSseEvent> Validate(IEnumerable<string> frames) => Validate(frames, allowEmpty: false);

	public List<AnthropicSseEvent> Validate(IEnumerable<string> frames, bool allowEmpty)
	{
		var events = frames.Select(Parse).ToList();
		if (events.Count == 0)
		{
			if (allowEmpty)
				return events;
			throw Fail("no events");
		}

		CheckGrammar(events);
		return events;
	}

	/// <summary>Parses a raw SSE text (frames separated by blank lines), as the real captures are stored.</summary>
	public List<AnthropicSseEvent> ValidateText(string sse) =>
		Validate(sse.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(f => f + "\n\n"));

	private AnthropicSseEvent Parse(string frame)
	{
		var lines = frame.Split('\n');
		if (lines.Length != 4 || lines[2] != string.Empty || lines[3] != string.Empty || !frame.EndsWith("\n\n", StringComparison.Ordinal))
			throw Fail($"frame is not exactly 'event:/data:/blank': {Show(frame)}");
		if (!lines[0].StartsWith("event: ", StringComparison.Ordinal) || !lines[1].StartsWith("data: ", StringComparison.Ordinal))
			throw Fail($"frame lacks event:/data: prefixes: {Show(frame)}");

		var type = lines[0]["event: ".Length..];
		var data = JsonNode.Parse(lines[1]["data: ".Length..]) as JsonObject ?? throw Fail($"data is not an object: {Show(frame)}");
		if ((string?)data["type"] != type)
			throw Fail($"event name '{type}' differs from data.type '{(string?)data["type"]}'");
		if (!KnownTypes.Contains(type))
			throw Fail($"unknown event type {type}");

		return new AnthropicSseEvent(type, data);
	}

	private void CheckGrammar(List<AnthropicSseEvent> events)
	{
		var started = false;
		var terminal = false;
		var deltaSeen = false;
		var nextIndex = 0;
		int? openIndex = null;
		string? openKind = null;

		foreach (var e in events)
		{
			if (terminal)
				throw Fail($"event {e.Type} after the terminal event");

			if (!started && e.Type != "message_start")
			{
				if (e.Type == "error" && events.Count == 1)
					return;
				throw Fail($"first event must be message_start, got {e.Type}");
			}

			switch (e.Type)
			{
				case "message_start":
					if (started)
						throw Fail("message_start twice");
					if ((string?)e.Data["message"]?["role"] != "assistant" || e.Data["message"]?["content"] is not JsonArray { Count: 0 })
						throw Fail("message_start must carry an assistant message with empty content");
					started = true;
					break;
				case "ping":
					break;
				case "content_block_start":
					if (openIndex != null)
						throw Fail($"block {e.Index} started while {openIndex} is still open");
					if (e.Index != nextIndex)
						throw Fail($"block index {e.Index}, expected {nextIndex}");
					openKind = (string?)e.Block["type"] ?? throw Fail("block without type");
					openIndex = nextIndex++;
					break;
				case "content_block_delta":
					CheckDelta(e, openIndex, openKind);
					break;
				case "content_block_stop":
					if (openIndex != e.Index)
						throw Fail($"stop for block {e.Index} but open block is {openIndex}");
					openIndex = null;
					break;
				case "message_delta":
					if (openIndex != null)
						throw Fail("message_delta while a block is open");
					if (deltaSeen)
						throw Fail("message_delta twice");
					if (e.Delta["stop_reason"] is not JsonValue)
						throw Fail("message_delta without stop_reason");
					deltaSeen = true;
					break;
				case "message_stop":
					if (!deltaSeen)
						throw Fail("message_stop without message_delta");
					terminal = true;
					break;
				case "error":
					terminal = true;
					break;
			}
		}

		if (!terminal)
			throw Fail("stream has no terminal event");
	}

	private void CheckDelta(AnthropicSseEvent e, int? openIndex, string? openKind)
	{
		if (openIndex != e.Index)
			throw Fail($"delta for block {e.Index} but open block is {openIndex}");

		var allowed = openKind switch
		{
			"text" => new[] { "text_delta" },
			"thinking" => new[] { "thinking_delta", "signature_delta" },
			"tool_use" => new[] { "input_json_delta" },
			_ => throw Fail($"unexpected block kind {openKind}"),
		};
		if (!allowed.Contains(e.DeltaType))
			throw Fail($"{e.DeltaType} inside a {openKind} block");
	}

	private static InvalidOperationException Fail(string message) => new("Anthropic SSE grammar violation: " + message);

	private static string Show(string frame) => frame.Replace("\n", "\\n");
}
