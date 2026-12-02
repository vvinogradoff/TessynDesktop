using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>
/// Incremental OpenAI SSE to Anthropic SSE translator (spec 2.3). One instance per streamed response. Feed it text or bytes
/// split anywhere; every call returns the Anthropic events (each a complete <c>event: x\ndata: y\n\n</c> frame) that became
/// available, so the caller can flush them one by one. Call <see cref="Complete"/> when the upstream body ends.
/// Not thread-safe; no I/O.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class OpenAiToAnthropicStreamTranslator
{
	private enum BlockKind { None, Thinking, Text, Tool }

	private readonly ApiModelTranslationOptions _options;
	private readonly JsonSerializerOptions _json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
	private readonly OpenAiUsageMapper _usageMapper = new();
	private readonly OpenAiStopReasonMapper _stopReasons = new();
	private readonly UpstreamErrorTranslator _errors = new();
	private readonly ReasoningSignatureCodec _codec = new();
	private readonly OpenAiToAnthropicResponseTranslator _responses = new();
	private readonly Decoder _decoder = new UTF8Encoding(false).GetDecoder();
	private readonly StringBuilder _line = new();
	private readonly JsonArray _reasoningDetails = [];

	private bool _started;
	private bool _finished;
	private string? _upstreamId;
	private string? _model;
	private BlockKind _open = BlockKind.None;
	private int _openIndex;
	private int _nextIndex;
	private string? _finishReason;
	private JsonNode? _usageNode;

	public OpenAiToAnthropicStreamTranslator(ApiModelTranslationOptions options)
	{
		_options = options;
	}

	/// <summary>True once message_stop or an error event has been produced; later input is ignored.</summary>
	public bool IsFinished => _finished;

	/// <summary>The stop reason sent in message_delta (null until then or after an error).</summary>
	public string? StopReason { get; private set; }

	/// <summary>The final usage (null until message_delta was produced).</summary>
	public ApiModelUsage? Usage { get; private set; }

	/// <summary>Things the gateway may want to log (unparsable chunks...).</summary>
	public List<string> Warnings { get; } = [];

	/// <summary>Feeds a chunk of already-decoded text; it may end mid-line.</summary>
	public IReadOnlyList<string> Feed(string text)
	{
		var events = new List<string>();
		_line.Append(text);
		DrainLines(events);
		return events;
	}

	/// <summary>Feeds raw bytes; multi-byte characters split across calls are handled.</summary>
	public IReadOnlyList<string> Feed(ReadOnlySpan<byte> bytes)
	{
		var chars = new char[_decoder.GetCharCount(bytes, false)];
		var count = _decoder.GetChars(bytes, chars, false);
		return Feed(new string(chars, 0, count));
	}

	/// <summary>The upstream body ended. Emits the terminal events, or an error event when the stream was truncated.</summary>
	public IReadOnlyList<string> Complete()
	{
		var events = new List<string>();
		if (_line.Length > 0)
		{
			ProcessLine(_line.ToString().TrimEnd('\r'), events);
			_line.Clear();
		}

		EndOfInput(events);
		return events;
	}

	private void DrainLines(List<string> events)
	{
		var text = _line.ToString();
		var start = 0;
		int newline;
		while ((newline = text.IndexOf('\n', start)) >= 0)
		{
			ProcessLine(text[start..newline].TrimEnd('\r'), events);
			start = newline + 1;
		}

		_line.Clear();
		_line.Append(text, start, text.Length - start);
	}

	private void ProcessLine(string line, List<string> events)
	{
		if (_finished || line.Length == 0)
			return;

		if (line[0] == ':')
		{
			if (_options.EmitPings && _started)
				Emit(events, EventTypes.Ping, new JsonObject());
			return;
		}

		if (!line.StartsWith("data:", StringComparison.Ordinal))
			return;

		var payload = line[5..].Trim();
		if (payload == Text.DoneMarker)
			EndOfInput(events);
		else if (payload.Length > 0)
			ProcessChunk(payload, events);
	}

	/// <summary>[DONE] or end of body: finish if the model finished, otherwise the stream was cut short.</summary>
	private void EndOfInput(List<string> events)
	{
		if (_finished)
			return;

		if (_finishReason != null && _started)
			Finalize(events);
		else
			Fail(events, new AnthropicErrorInfo(502, ErrorTypes.Api, Text.StreamEndedMessage));
	}

	private void ProcessChunk(string payload, List<string> events)
	{
		JsonObject? chunk;
		try
		{
			chunk = JsonNode.Parse(payload) as JsonObject;
		}
		catch (JsonException)
		{
			chunk = null;
		}

		if (chunk == null)
		{
			Warnings.Add("ignored an unparsable upstream chunk");
			return;
		}

		var choice = chunk["choices"].AsArr()?.FirstOrDefault().AsObj();
		var error = chunk["error"] ?? choice?["error"];
		if (error != null || choice?["finish_reason"].AsString() == FinishReasons.Error)
		{
			Fail(events, error == null
				? new AnthropicErrorInfo(502, ErrorTypes.Api, "upstream reported an error")
				: _errors.DescribeInline(error));
			return;
		}

		_upstreamId ??= chunk["id"].AsString();
		_model ??= chunk["model"].AsString();
		if (choice != null)
		{
			EnsureStarted(events);
			ProcessDelta(choice["delta"].AsObj(), events);
			_finishReason ??= NonEmpty(choice["finish_reason"].AsString());
		}

		_usageNode = chunk["usage"] ?? _usageNode;
		if (_finishReason != null && _usageNode != null)
			Finalize(events);
	}

	private static string? NonEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

	private void ProcessDelta(JsonObject? delta, List<string> events)
	{
		if (delta == null)
			return;

		CollectReasoningDetails(delta["reasoning_details"].AsArr());
		var reasoning = ReasoningFragment(delta);
		if (reasoning.Length > 0)
		{
			EnsureBlock(events, BlockKind.Thinking);
			EmitDelta(events, _openIndex, DeltaTypes.Thinking, "thinking", reasoning);
		}

		var text = TextFragment(delta["content"]);
		if (text.Length > 0)
		{
			EnsureBlock(events, BlockKind.Text);
			EmitDelta(events, _openIndex, DeltaTypes.Text, "text", text);
		}

		if (delta["tool_calls"] is JsonArray calls)
			foreach (var call in calls.OfType<JsonObject>())
				OnToolFragment(events, call);
	}

	/// <summary>One source only: delta.reasoning, else delta.reasoning_content, else the reasoning_details texts (never summed).</summary>
	private string ReasoningFragment(JsonObject delta)
	{
		if (delta["reasoning"].AsString() is { Length: > 0 } reasoning)
			return reasoning;
		if (delta["reasoning_content"].AsString() is { Length: > 0 } content)
			return content;

		return string.Concat(delta["reasoning_details"].AsArr()?.OfType<JsonObject>().Select(d => d["text"].AsString()) ?? []);
	}

	private string TextFragment(JsonNode? content)
	{
		if (content.AsString() is { } text)
			return text;

		return content is JsonArray parts
			? string.Concat(parts.OfType<JsonObject>().Select(p => p["text"].AsString()))
			: string.Empty;
	}

	/// <summary>Keeps the details for the signature round trip, merging consecutive text fragments of the same entry.</summary>
	private void CollectReasoningDetails(JsonArray? details)
	{
		if (!_options.EchoReasoning || details == null)
			return;

		foreach (var detail in details.OfType<JsonObject>())
		{
			var last = _reasoningDetails.Count > 0 ? _reasoningDetails[^1] as JsonObject : null;
			var mergeable = last != null
				&& detail["type"].AsString() == "reasoning.text"
				&& last["type"].AsString() == "reasoning.text"
				&& last["index"].AsInt() == detail["index"].AsInt()
				&& last["format"].AsString() == detail["format"].AsString()
				&& detail["signature"] == null;
			if (mergeable)
				last!["text"] = last["text"].AsString() + detail["text"].AsString();
			else
				_reasoningDetails.Add(detail.DeepClone());
		}
	}

	// ---- emission ----

	private void EnsureStarted(List<string> events)
	{
		if (_started)
			return;

		_started = true;
		var message = new JsonObject
		{
			["id"] = _responses.MessageId(_upstreamId),
			["type"] = BlockTypes.Message,
			["role"] = Roles.Assistant,
			["model"] = _model ?? _options.ProviderModel,
			["content"] = new JsonArray(),
			["stop_reason"] = null,
			["stop_sequence"] = null,
			["usage"] = new JsonObject { ["input_tokens"] = _options.EstimatedInputTokens, ["output_tokens"] = 1 },
		};
		Emit(events, EventTypes.MessageStart, new JsonObject { ["message"] = message });
	}

	/// <summary>Makes a thinking or text block the open one; a tool block is opened by <see cref="PumpTools"/>.</summary>
	private void EnsureBlock(List<string> events, BlockKind kind)
	{
		PumpTools(events, final: true);
		if (_open == kind)
			return;

		CloseOpenBlock(events);
		var block = kind == BlockKind.Thinking
			? new JsonObject { ["type"] = BlockTypes.Thinking, ["thinking"] = string.Empty, ["signature"] = string.Empty }
			: new JsonObject { ["type"] = BlockTypes.Text, ["text"] = string.Empty };
		OpenBlock(events, kind, block);
	}

	private void OpenBlock(List<string> events, BlockKind kind, JsonObject block)
	{
		_open = kind;
		_openIndex = _nextIndex++;
		Emit(events, EventTypes.ContentBlockStart, new JsonObject { ["index"] = _openIndex, ["content_block"] = block });
	}

	/// <summary>Closes a thinking or text block (a thinking block first gets its signature when echoing); tools close themselves.</summary>
	private void CloseOpenBlock(List<string> events)
	{
		if (_open == BlockKind.None)
			return;

		if (_open == BlockKind.Thinking && _options.EchoReasoning)
			EmitDelta(events, _openIndex, DeltaTypes.Signature, "signature", _codec.Encode(_reasoningDetails));

		Emit(events, EventTypes.ContentBlockStop, new JsonObject { ["index"] = _openIndex });
		_open = BlockKind.None;
	}

	private void EmitDelta(List<string> events, int index, string deltaType, string field, string value) =>
		Emit(events, EventTypes.ContentBlockDelta, new JsonObject
		{
			["index"] = index,
			["delta"] = new JsonObject { ["type"] = deltaType, [field] = value },
		});

	private void Finalize(List<string> events)
	{
		EnsureStarted(events);
		PumpTools(events, final: true);
		CloseOpenBlock(events);

		Usage = _usageMapper.Map(_usageNode);
		StopReason = _stopReasons.Map(_finishReason, _tools.Count > 0);
		Emit(events, EventTypes.MessageDelta, new JsonObject
		{
			["delta"] = new JsonObject { ["stop_reason"] = StopReason, ["stop_sequence"] = null },
			["usage"] = _usageMapper.ToJson(Usage),
		});
		Emit(events, EventTypes.MessageStop, new JsonObject());
		_finished = true;
	}

	/// <summary>Ends the stream with an error event: the open block is closed, no message_stop follows.</summary>
	private void Fail(List<string> events, AnthropicErrorInfo info)
	{
		if (_started && _open != BlockKind.None)
		{
			Emit(events, EventTypes.ContentBlockStop, new JsonObject { ["index"] = _openIndex });
			_open = BlockKind.None;
		}

		events.Add(Frame(EventTypes.Error, JsonNode.Parse(_errors.BuildJson(info))!.AsObject()));
		_finished = true;
	}

	private void Emit(List<string> events, string type, JsonObject data)
	{
		var payload = new JsonObject { ["type"] = type };
		foreach (var property in data.ToList())
		{
			data.Remove(property.Key);
			payload[property.Key] = property.Value;
		}

		events.Add(Frame(type, payload));
	}

	private string Frame(string type, JsonObject payload) => $"event: {type}\ndata: {payload.ToJsonString(_json)}\n\n";
}
