using System;
using System.IO;
using System.Text.Json;

namespace TessynDesktop.Services.ApiModels;

/// <summary>
/// The only two edits pass-through makes to the CLI's body (FR.34.15): <c>model</c> becomes the provider model name and
/// <c>metadata.user_id</c> is removed (an emptied <c>metadata</c> too). Every other member is copied as its original bytes.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class AnthropicBodyRewriter
{
	private const string ModelMember = "model";
	private const string MetadataMember = "metadata";
	private const string UserIdMember = "user_id";

	/// <exception cref="JsonException">The body is not a JSON object.</exception>
	public byte[] Rewrite(byte[] body, string providerModel)
	{
		using var document = JsonDocument.Parse(body);
		if (document.RootElement.ValueKind != JsonValueKind.Object)
			throw new JsonException("The body must be a JSON object.");

		using var output = new MemoryStream(body.Length + 64);
		using (var writer = new Utf8JsonWriter(output))
		{
			writer.WriteStartObject();
			var wroteModel = false;
			foreach (var member in document.RootElement.EnumerateObject())
			{
				if (member.NameEquals(ModelMember))
				{
					writer.WriteString(ModelMember, providerModel);
					wroteModel = true;
				}
				else if (member.NameEquals(MetadataMember) && member.Value.ValueKind == JsonValueKind.Object)
					WriteMetadata(writer, member.Value);
				else
				{
					writer.WritePropertyName(member.Name);
					writer.WriteRawValue(member.Value.GetRawText(), skipInputValidation: true);
				}
			}

			if (!wroteModel)
				writer.WriteString(ModelMember, providerModel);
			writer.WriteEndObject();
		}

		return output.ToArray();
	}

	private static void WriteMetadata(Utf8JsonWriter writer, JsonElement metadata)
	{
		var kept = 0;
		foreach (var member in metadata.EnumerateObject())
			if (!member.NameEquals(UserIdMember))
				kept++;
		if (kept == 0)
			return;

		writer.WritePropertyName(MetadataMember);
		writer.WriteStartObject();
		foreach (var member in metadata.EnumerateObject())
		{
			if (member.NameEquals(UserIdMember))
				continue;
			writer.WritePropertyName(member.Name);
			writer.WriteRawValue(member.Value.GetRawText(), skipInputValidation: true);
		}

		writer.WriteEndObject();
	}
}
