using System.Text.Json.Nodes;
using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels.Translation;

public sealed partial class AnthropicToOpenAiRequestTranslator
{
	private const string SchemaKey = "$schema";
	private const string CustomToolType = "custom";

	/// <summary>tools and tool_choice (spec 1.4). Server tools are dropped; with no tool left both fields are omitted.</summary>
	private void AddTools(JsonObject source, JsonObject result, List<string> warnings)
	{
		var tools = new JsonArray();
		foreach (var tool in source["tools"].AsArr()?.OfType<JsonObject>() ?? [])
		{
			var name = tool["name"].AsString();
			var type = tool["type"].AsString();
			if (string.IsNullOrEmpty(name) || (type != null && type != CustomToolType))
			{
				warnings.Add($"dropped server tool {type ?? name}");
				continue;
			}

			tools.Add(ToFunction(tool, name));
		}

		if (tools.Count == 0)
			return;

		result["tools"] = tools;
		var choice = source["tool_choice"].AsObj();
		var mapped = MapToolChoice(choice);
		if (mapped != null)
			result["tool_choice"] = mapped;
		if (choice?["disable_parallel_tool_use"].AsBool() == true)
			result["parallel_tool_calls"] = false;
	}

	private JsonObject ToFunction(JsonObject tool, string name)
	{
		var function = new JsonObject { ["name"] = name };
		if (tool["description"].AsString() is { } description)
			function["description"] = description;

		var schema = tool["input_schema"].AsObj()?.DeepClone().AsObject() ?? new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() };
		schema.Remove(SchemaKey);
		function["parameters"] = schema;
		return new JsonObject { ["type"] = BlockTypes.Function, ["function"] = function };
	}

	private JsonNode? MapToolChoice(JsonObject? choice) => choice?["type"].AsString() switch
	{
		ToolChoice.Any => ToolChoice.Required,
		ToolChoice.None => ToolChoice.None,
		ToolChoice.Tool when choice["name"].AsString() is { } name => new JsonObject
		{
			["type"] = BlockTypes.Function,
			["function"] = new JsonObject { ["name"] = name },
		},
		null => null,
		_ => ToolChoice.Auto,
	};
}
