using System.Text;
using System.Text.Json.Nodes;
using TessynDesktop.Services.ApiModels.Translation;

namespace TessynDesktop.Tests.ApiModels.Translation;

/// <summary>Drives the stream translator the way a gateway would and validates the grammar of what comes out.</summary>
internal static class StreamHarness
{
	public const string Model = "provider/model-x";

	public static ApiModelTranslationOptions Options(bool echo = false, bool pings = false) =>
		new(Model, EchoReasoning: echo, EmitPings: pings, EstimatedInputTokens: 42);

	/// <summary>Feeds the whole text in pieces of chunkSize characters, then completes. Returns every frame.</summary>
	public static List<string> Run(string sse, ApiModelTranslationOptions? options = null, int chunkSize = int.MaxValue, bool complete = true)
	{
		var translator = new OpenAiToAnthropicStreamTranslator(options ?? Options());
		return Run(translator, sse, chunkSize, complete);
	}

	public static List<string> Run(OpenAiToAnthropicStreamTranslator translator, string sse, int chunkSize = int.MaxValue, bool complete = true)
	{
		var frames = new List<string>();
		for (var i = 0; i < sse.Length; i += chunkSize)
			frames.AddRange(translator.Feed(sse.Substring(i, Math.Min(chunkSize, sse.Length - i))));
		if (complete)
			frames.AddRange(translator.Complete());
		return frames;
	}

	/// <summary>Same, but as UTF-8 bytes split every <paramref name="byteChunk"/> bytes (cutting multi-byte characters).</summary>
	public static List<string> RunBytes(string sse, int byteChunk, ApiModelTranslationOptions? options = null)
	{
		var translator = new OpenAiToAnthropicStreamTranslator(options ?? Options());
		var bytes = Encoding.UTF8.GetBytes(sse);
		var frames = new List<string>();
		for (var i = 0; i < bytes.Length; i += byteChunk)
			frames.AddRange(translator.Feed(bytes.AsSpan(i, Math.Min(byteChunk, bytes.Length - i))));
		frames.AddRange(translator.Complete());
		return frames;
	}

	public static List<AnthropicSseEvent> Validated(IEnumerable<string> frames) => new AnthropicSseValidator().Validate(frames);

	/// <summary>An OpenAI chunk line: <c>data: {...}</c> plus the blank separator.</summary>
	public static string Chunk(object? delta, string? finish = null, string? usage = null, string id = "gen-1-abc") =>
		"data: " + new JsonObject
		{
			["id"] = id,
			["object"] = "chat.completion.chunk",
			["model"] = Model,
			["choices"] = new JsonArray(new JsonObject
			{
				["index"] = 0,
				["delta"] = delta == null ? new JsonObject() : JsonNode.Parse(delta.ToString()!),
				["finish_reason"] = finish,
			}),
			["usage"] = usage == null ? null : JsonNode.Parse(usage),
		}.ToJsonString() + "\n\n";

	public static string Done => "data: [DONE]\n\n";

	public static string TextChunk(string text) => Chunk(new JsonObject { ["role"] = "assistant", ["content"] = text }.ToJsonString());

	public static string ReasoningChunk(string text) =>
		Chunk(new JsonObject { ["role"] = "assistant", ["content"] = "", ["reasoning"] = text }.ToJsonString());

	public static string ToolChunk(int index, string? id, string? name, string? args) =>
		Chunk(new JsonObject
		{
			["role"] = "assistant",
			["content"] = null,
			["tool_calls"] = new JsonArray(new JsonObject
			{
				["index"] = index,
				["id"] = id,
				["type"] = id == null ? null : "function",
				["function"] = new JsonObject { ["name"] = name, ["arguments"] = args },
			}),
		}.ToJsonString());

	public static string Usage(int prompt, int completion, int cached = 0) =>
		new JsonObject
		{
			["prompt_tokens"] = prompt,
			["completion_tokens"] = completion,
			["total_tokens"] = prompt + completion,
			["cost"] = 0.001,
			["prompt_tokens_details"] = new JsonObject { ["cached_tokens"] = cached, ["cache_write_tokens"] = 0 },
			["completion_tokens_details"] = new JsonObject { ["reasoning_tokens"] = 0 },
		}.ToJsonString();

	/// <summary>The concatenated text of every delta of the given type, per block index.</summary>
	public static string Joined(IEnumerable<AnthropicSseEvent> events, string deltaType, string field) =>
		string.Concat(events.Where(e => e.Type == "content_block_delta" && e.DeltaType == deltaType).Select(e => (string)e.Delta[field]!));

	/// <summary>The tool_use blocks as (id, name, parsed input), by reassembling partial_json per block.</summary>
	public static List<(string Id, string Name, JsonNode? Input)> ToolUses(IEnumerable<AnthropicSseEvent> events)
	{
		var list = events.ToList();
		var result = new List<(string, string, JsonNode?)>();
		foreach (var start in list.Where(e => e.Type == "content_block_start" && (string?)e.Block["type"] == "tool_use"))
		{
			var json = string.Concat(list
				.Where(e => e.Type == "content_block_delta" && e.Index == start.Index)
				.Select(e => (string)e.Delta["partial_json"]!));
			result.Add(((string)start.Block["id"]!, (string)start.Block["name"]!, JsonNode.Parse(json)));
		}

		return result;
	}

	public static string[] Types(IEnumerable<AnthropicSseEvent> events) => events.Select(e => e.Type).ToArray();
}
