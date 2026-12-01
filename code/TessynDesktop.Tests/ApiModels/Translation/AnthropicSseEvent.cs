using System.Text.Json.Nodes;

namespace TessynDesktop.Tests.ApiModels.Translation;

/// <summary>One parsed Anthropic SSE frame.</summary>
internal sealed record AnthropicSseEvent(string Type, JsonObject Data)
{
	public int Index => (int)Data["index"]!;

	public JsonObject Delta => Data["delta"]!.AsObject();

	public JsonObject Block => Data["content_block"]!.AsObject();

	public string DeltaType => (string)Delta["type"]!;
}
