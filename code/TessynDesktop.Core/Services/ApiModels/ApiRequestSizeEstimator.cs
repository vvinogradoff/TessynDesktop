using System.Text.Json.Nodes;

namespace TessynDesktop.Services.ApiModels;

/// <summary>
/// The cheap size estimate of the guards (FR.34.34, FR.34.35): characters / 4 over an Anthropic request, with an image or document block
/// at a fixed cost. It walks the parsed JSON instead of serialising it, so a 1 MB base64 image costs nothing to skip.
/// </summary>
/// <remarks>Created by Claude</remarks>
public static class ApiRequestSizeEstimator
{
	private const string TypeProperty = "type";
	private const string SourceProperty = "source";

	/// <summary>Estimated tokens of a node.</summary>
	public static double Tokens(JsonNode? node) => Chars(node) / Constants.ApiModels.GuardCharsPerToken;

	/// <summary>Estimated tokens of a whole request: every member except <c>model</c> and the flags.</summary>
	public static double RequestTokens(JsonObject body)
	{
		double chars = 0;
		foreach (var (name, value) in body)
			chars += name.Length + 3 + Chars(value);
		return chars / Constants.ApiModels.GuardCharsPerToken;
	}

	private static double Chars(JsonNode? node)
	{
		switch (node)
		{
			case null:
				return 4;

			case JsonObject obj:
				if (IsBinaryBlock(obj))
					return Constants.ApiModels.GuardBinaryBlockTokens * Constants.ApiModels.GuardCharsPerToken;
				double sum = 2;
				foreach (var (name, value) in obj)
					sum += name.Length + 4 + Chars(value);
				return sum;

			case JsonArray array:
				double total = 2;
				foreach (var item in array)
					total += Chars(item) + 1;
				return total;

			default:
				return node.GetValueKind() == System.Text.Json.JsonValueKind.String
					? (node.GetValue<string>()?.Length ?? 0) + 2
					: node.ToJsonString().Length;
		}
	}

	/// <summary>An Anthropic <c>image</c> or <c>document</c> block with a <c>source</c>.</summary>
	private static bool IsBinaryBlock(JsonObject obj)
	{
		if (!obj.ContainsKey(SourceProperty) || obj[TypeProperty] is not JsonValue type || !type.TryGetValue<string>(out var kind))
			return false;
		return kind is "image" or "document";
	}
}
