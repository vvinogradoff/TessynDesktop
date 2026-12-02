using System.Text.Json.Nodes;

namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>Tolerant readers: a wrong-typed or missing node yields null instead of throwing.</summary>
/// <remarks>Created by Claude</remarks>
internal static class JsonNodeExtensions
{
	public static string? AsString(this JsonNode? node) =>
		node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

	public static bool? AsBool(this JsonNode? node) =>
		node is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;

	public static int? AsInt(this JsonNode? node)
	{
		if (node is not JsonValue value)
			return null;
		if (value.TryGetValue<int>(out var i))
			return i;
		if (value.TryGetValue<long>(out var l))
			return (int)Math.Clamp(l, int.MinValue, int.MaxValue);
		if (value.TryGetValue<double>(out var d))
			return (int)Math.Clamp(d, int.MinValue, int.MaxValue);
		return null;
	}

	public static double? AsDouble(this JsonNode? node) =>
		node is JsonValue value && value.TryGetValue<double>(out var d) ? d : null;

	public static JsonObject? AsObj(this JsonNode? node) => node as JsonObject;

	public static JsonArray? AsArr(this JsonNode? node) => node as JsonArray;
}
