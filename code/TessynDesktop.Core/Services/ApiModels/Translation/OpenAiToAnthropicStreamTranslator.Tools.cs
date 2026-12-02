using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels.Translation;

public sealed partial class OpenAiToAnthropicStreamTranslator
{
	private enum ToolPhase { Pending, Open, Done }

	/// <summary>One upstream tool call. Arguments are buffered until the call may be shown, then streamed live.</summary>
	private sealed class ToolState
	{
		public required int UpstreamIndex { get; init; }
		public required string Id { get; init; }
		public string Name { get; set; } = string.Empty;
		public StringBuilder Args { get; } = new();
		public ToolPhase Phase { get; set; } = ToolPhase.Pending;
		public int BlockIndex { get; set; }
	}

	private readonly List<ToolState> _tools = [];

	/// <summary>
	/// A tool_calls fragment. The first fragment of an index carries the id and name; later ones only arguments. Anthropic allows
	/// one open block, so only one tool is streamed live; the others buffer until the open one is complete (valid JSON) or the
	/// message ends. That keeps interleaved fragments correct and sequential calls nearly live.
	/// </summary>
	private void OnToolFragment(List<string> events, JsonObject call)
	{
		var index = call["index"].AsInt() ?? 0;
		var function = call["function"].AsObj();
		var id = NonEmpty(call["id"].AsString());
		var state = _tools.LastOrDefault(t => t.UpstreamIndex == index);

		if (state == null || (id != null && id != state.Id))
		{
			state = new ToolState { UpstreamIndex = index, Id = id ?? Text.ToolIdPrefix + Guid.NewGuid().ToString("N") };
			_tools.Add(state);
		}

		if (state.Name.Length == 0 && NonEmpty(function?["name"].AsString()) is { } name)
			state.Name = name;

		if (state.Phase == ToolPhase.Done)
		{
			Warnings.Add($"ignored arguments for the finished tool call {state.Id}");
			return;
		}

		var fragment = function?["arguments"].AsString() ?? string.Empty;
		state.Args.Append(fragment);
		if (state.Phase == ToolPhase.Open && fragment.Length > 0)
			EmitDelta(events, state.BlockIndex, DeltaTypes.InputJson, "partial_json", fragment);

		PumpTools(events, final: false);
	}

	/// <summary>
	/// Moves the tool queue forward: closes the open tool once it is complete (or at the end), then opens the next pending one,
	/// flushing the arguments it buffered. With final, every tool is opened and closed.
	/// </summary>
	private void PumpTools(List<string> events, bool final)
	{
		while (true)
		{
			var open = _tools.FirstOrDefault(t => t.Phase == ToolPhase.Open);
			var next = _tools.FirstOrDefault(t => t.Phase == ToolPhase.Pending);
			if (open != null)
			{
				if (!final && (next == null || !IsCompleteJson(open.Args)))
					return;

				CloseTool(events, open);
			}

			if (next == null)
				return;

			OpenTool(events, next);
		}
	}

	private void OpenTool(List<string> events, ToolState tool)
	{
		CloseOpenBlock(events);
		tool.Phase = ToolPhase.Open;
		var block = new JsonObject
		{
			["type"] = BlockTypes.ToolUse,
			["id"] = tool.Id,
			["name"] = tool.Name,
			["input"] = new JsonObject(),
		};
		OpenBlock(events, BlockKind.Tool, block);
		tool.BlockIndex = _openIndex;
		if (tool.Args.Length > 0)
			EmitDelta(events, tool.BlockIndex, DeltaTypes.InputJson, "partial_json", tool.Args.ToString());
	}

	/// <summary>A tool that never received arguments gets "{}" so the client has valid input.</summary>
	private void CloseTool(List<string> events, ToolState tool)
	{
		if (tool.Args.ToString().Trim().Length == 0)
			EmitDelta(events, tool.BlockIndex, DeltaTypes.InputJson, "partial_json", "{}");

		Emit(events, EventTypes.ContentBlockStop, new JsonObject { ["index"] = tool.BlockIndex });
		tool.Phase = ToolPhase.Done;
		_open = BlockKind.None;
	}

	private bool IsCompleteJson(StringBuilder args)
	{
		var text = args.ToString().TrimEnd();
		if (!text.EndsWith('}'))
			return false;

		try
		{
			using var _ = JsonDocument.Parse(text);
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}
}
