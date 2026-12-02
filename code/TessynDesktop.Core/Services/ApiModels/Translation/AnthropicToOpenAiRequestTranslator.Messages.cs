using System.Text;
using System.Text.Json.Nodes;
using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels.Translation;

public sealed partial class AnthropicToOpenAiRequestTranslator
{
	/// <summary>system (string or text blocks) to one system message; the CLI billing-header block is dropped.</summary>
	private void AddSystem(JsonNode? system, JsonArray messages)
	{
		var text = system.AsString();
		if (system is JsonArray blocks)
			text = string.Join(
				Text.SystemSeparator,
				blocks.OfType<JsonObject>()
					.Where(b => b["type"].AsString() is null or BlockTypes.Text)
					.Select(b => b["text"].AsString())
					.Where(t => !string.IsNullOrEmpty(t) && !t.StartsWith(Text.BillingHeaderPrefix, StringComparison.Ordinal)));

		if (!string.IsNullOrEmpty(text))
			messages.Add(new JsonObject { ["role"] = Roles.System, ["content"] = text });
	}

	private void AddMessages(JsonArray? input, JsonArray output, ApiModelTranslationOptions options, List<string> warnings)
	{
		foreach (var message in input?.OfType<JsonObject>() ?? [])
		{
			var role = message["role"].AsString();
			if (role == Roles.Assistant)
				AddAssistant(message["content"], output, options, warnings);
			else if (role == Roles.System)
				AddSystem(message["content"], output);
			else
				AddUser(message["content"], output, options, warnings);
		}
	}

	// ---- user ----

	private void AddUser(JsonNode? content, JsonArray output, ApiModelTranslationOptions options, List<string> warnings)
	{
		if (content is not JsonArray blocks)
		{
			if (content.AsString() is { Length: > 0 } text)
				AppendUserParts(output, [TextPart(text)]);
			return;
		}

		var toolMessages = new List<JsonObject>();
		var toolImageParts = new List<JsonObject>();
		var parts = new List<JsonObject>();
		foreach (var block in blocks.OfType<JsonObject>())
		{
			switch (block["type"].AsString())
			{
				case BlockTypes.ToolResult:
					toolMessages.Add(ToolMessage(block, toolImageParts, options, warnings));
					break;
				case BlockTypes.Text:
					if (block["text"].AsString() is { Length: > 0 } text)
						parts.Add(TextPart(text));
					break;
				case BlockTypes.Image:
					AddIfNotNull(parts, options.SupportsVision ? ImagePart(block, warnings) : TextPart(Text.ImageOmitted));
					break;
				case BlockTypes.Document:
					AddIfNotNull(parts, DocumentPart(block));
					break;
				default:
					warnings.Add($"dropped user block {block["type"].AsString()}");
					break;
			}
		}

		foreach (var toolMessage in toolMessages)
			output.Add(toolMessage);
		AppendUserParts(output, [.. toolImageParts, .. parts]);
	}

	private void AddIfNotNull(List<JsonObject> parts, JsonObject? part)
	{
		if (part != null)
			parts.Add(part);
	}

	/// <summary>Adds a user message; merges into the previous one when that is a user message too (stricter providers 400 otherwise).</summary>
	private void AppendUserParts(JsonArray output, List<JsonObject> parts)
	{
		if (parts.Count == 0)
			return;

		if (output.Count > 0 && output[^1] is JsonObject last && last["role"].AsString() == Roles.User)
		{
			var merged = last["content"] is JsonArray existing
				? existing
				: new JsonArray(TextPart(last["content"].AsString() ?? string.Empty));
			foreach (var part in parts)
				merged.Add(part);
			last["content"] = merged;
			return;
		}

		JsonNode content = parts is [{ } only] && only["type"].AsString() == BlockTypes.Text
			? only["text"]!.GetValue<string>()
			: new JsonArray(parts.Cast<JsonNode>().ToArray());
		output.Add(new JsonObject { ["role"] = Roles.User, ["content"] = content });
	}

	private JsonObject TextPart(string text) => new() { ["type"] = BlockTypes.Text, ["text"] = text };

	private JsonObject? ImagePart(JsonObject block, List<string> warnings)
	{
		var source = block["source"].AsObj();
		var url = source?["type"].AsString() switch
		{
			"base64" => $"data:{source["media_type"].AsString() ?? "image/png"};base64,{source["data"].AsString()}",
			"url" => source["url"].AsString(),
			_ => null,
		};
		if (url == null)
		{
			warnings.Add("dropped image with unsupported source");
			return null;
		}

		return new JsonObject
		{
			["type"] = BlockTypes.ImageUrl,
			["image_url"] = new JsonObject { ["url"] = url },
		};
	}

	/// <summary>document: PDFs become a file part, plain text a text part, anything else a placeholder text.</summary>
	private JsonObject? DocumentPart(JsonObject block)
	{
		var source = block["source"].AsObj();
		var title = block["title"].AsString();
		switch (source?["type"].AsString())
		{
			case "base64" when source["media_type"].AsString() == Text.PdfMediaType:
				return new JsonObject
				{
					["type"] = BlockTypes.File,
					["file"] = new JsonObject
					{
						["filename"] = title ?? Text.DefaultDocumentName,
						["file_data"] = $"data:{Text.PdfMediaType};base64,{source["data"].AsString()}",
					},
				};
			case "text":
				return TextPart(source["data"].AsString() ?? string.Empty);
			case "content" when source["content"] is JsonArray inner:
				return TextPart(string.Join(Text.ToolResultSeparator, inner.OfType<JsonObject>().Select(b => b["text"].AsString()).Where(t => t != null)));
			default:
				return TextPart($"[document {title ?? source?["url"].AsString() ?? source?["media_type"].AsString() ?? string.Empty} not supported]".Replace("  ", " "));
		}
	}

	// ---- tool results ----

	/// <summary>
	/// tool_result to a tool message (spec 1.2). Images inside a result cannot live in a tool message: they are added
	/// to <paramref name="imageParts"/> for the user message that follows.
	/// </summary>
	private JsonObject ToolMessage(JsonObject block, List<JsonObject> imageParts, ApiModelTranslationOptions options, List<string> warnings)
	{
		var id = block["tool_use_id"].AsString() ?? string.Empty;
		var texts = new List<string>();
		switch (block["content"])
		{
			case JsonArray items:
				foreach (var item in items.OfType<JsonObject>())
					CollectToolResultItem(item, id, texts, imageParts, options, warnings);
				break;
			default:
				if (block["content"].AsString() is { } plain)
					texts.Add(plain);
				break;
		}

		var text = string.Join(Text.ToolResultSeparator, texts);
		if (string.IsNullOrWhiteSpace(text))
			text = Text.NoOutput;
		if (block["is_error"].AsBool() == true && !text.StartsWith(Text.ErrorPrefix, StringComparison.Ordinal))
			text = Text.ErrorPrefix + text;

		return new JsonObject { ["role"] = Roles.Tool, ["tool_call_id"] = id, ["content"] = text };
	}

	private void CollectToolResultItem(JsonObject item, string toolUseId, List<string> texts, List<JsonObject> imageParts, ApiModelTranslationOptions options, List<string> warnings)
	{
		switch (item["type"].AsString())
		{
			case BlockTypes.Text:
				if (item["text"].AsString() is { } text)
					texts.Add(text);
				break;
			case BlockTypes.Image when !options.SupportsVision:
				texts.Add(Text.ImageOmitted);
				break;
			case BlockTypes.Image:
				var image = ImagePart(item, warnings);
				if (image == null)
					break;
				imageParts.Add(TextPart($"[image returned by tool call {toolUseId}]"));
				imageParts.Add(image);
				break;
			case BlockTypes.ToolReference:
				texts.Add($"[tool reference: {item["tool_name"].AsString()}]");
				break;
			default:
				warnings.Add($"dropped tool_result block {item["type"].AsString()}");
				break;
		}
	}

	// ---- assistant ----

	private void AddAssistant(JsonNode? content, JsonArray output, ApiModelTranslationOptions options, List<string> warnings)
	{
		if (content is not JsonArray blocks)
		{
			if (content.AsString() is { Length: > 0 } plain)
				output.Add(new JsonObject { ["role"] = Roles.Assistant, ["content"] = plain });
			return;
		}

		var text = new StringBuilder();
		var toolCalls = new JsonArray();
		var thinkingText = new StringBuilder();
		var details = new JsonArray();
		foreach (var block in blocks.OfType<JsonObject>())
		{
			switch (block["type"].AsString())
			{
				case BlockTypes.Text:
					text.Append(block["text"].AsString());
					break;
				case BlockTypes.ToolUse:
					toolCalls.Add(ToolCall(block));
					break;
				case BlockTypes.Thinking when options.EchoReasoning:
					thinkingText.Append(block["thinking"].AsString());
					foreach (var detail in _codec.Decode(block["signature"].AsString()) ?? [])
						details.Add(detail?.DeepClone());
					break;
				case BlockTypes.Thinking or BlockTypes.RedactedThinking:
					break;
				default:
					warnings.Add($"dropped assistant block {block["type"].AsString()}");
					break;
			}
		}

		if (text.Length == 0 && toolCalls.Count == 0)
			return;

		var message = new JsonObject
		{
			["role"] = Roles.Assistant,
			["content"] = text.Length > 0 ? text.ToString() : null,
		};
		if (toolCalls.Count > 0)
		{
			message["tool_calls"] = toolCalls;
			AddEchoedReasoning(message, thinkingText.ToString(), details);
		}

		output.Add(message);
	}

	/// <summary>EchoReasoning: only assistant turns with tool calls get the provider reasoning back (reasoning_details, else the plain text).</summary>
	private void AddEchoedReasoning(JsonObject message, string thinkingText, JsonArray details)
	{
		if (details.Count > 0)
			message["reasoning_details"] = details;
		else if (thinkingText.Length > 0)
			message["reasoning"] = thinkingText;
	}

	private JsonObject ToolCall(JsonObject block)
	{
		var input = block["input"];
		var arguments = input is JsonObject or JsonArray ? input.ToJsonString(_json) : "{}";
		return new JsonObject
		{
			["id"] = block["id"].AsString(),
			["type"] = BlockTypes.Function,
			["function"] = new JsonObject { ["name"] = block["name"].AsString(), ["arguments"] = arguments },
		};
	}
}
