using System.Text.Json.Serialization;

namespace TessynDesktop.Models;

/// <summary>The kind of a model domain (FR.16.7): the provider a model's turns run on and bill to. Stored by name in appsettings.json.</summary>
/// <remarks>Created by Claude</remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModelDomainKind
{
	Claude,
	Gpt,
	Local,
	Api,
}
