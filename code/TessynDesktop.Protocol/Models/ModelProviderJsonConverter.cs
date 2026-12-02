using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TessynDesktop.Models;

/// <summary>
/// Reads and writes <see cref="ModelProvider"/> as its camel-case name (<c>anthropic</c>, <c>ollama</c>, <c>openAI</c>, <c>api</c>) and reads a name it does
/// not know as <see cref="ModelProvider.Api"/>, so a client of an older build never throws on a provider added later and never files the model under
/// Claude (FR.34.9, TC.AM.29).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ModelProviderJsonConverter : JsonConverter<ModelProvider>
{
	public override ModelProvider Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		if (reader.TokenType == JsonTokenType.String)
		{
			var text = reader.GetString();
			foreach (var value in Enum.GetValues<ModelProvider>())
			{
				if (string.Equals(Name(value), text, StringComparison.OrdinalIgnoreCase))
					return value;
			}
		}
		else if (reader.TokenType != JsonTokenType.Number)
		{
			throw new JsonException("A model provider is a string.");
		}

		return ModelProvider.Api;
	}

	public override void Write(Utf8JsonWriter writer, ModelProvider value, JsonSerializerOptions options) => writer.WriteStringValue(Name(value));

	private static string Name(ModelProvider value) => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}
