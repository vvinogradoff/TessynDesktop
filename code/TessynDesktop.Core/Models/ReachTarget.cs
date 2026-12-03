using System.Text.Json.Serialization;

namespace TessynDesktop.Models;

/// <summary>A column of the reach table (FR.16.8): what a session's workers may use. Stored by name in appsettings.json.</summary>
/// <remarks>Created by Claude</remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReachTarget
{
	Claude,
	Gpt,
	ApiSameEndpoint,
	ApiOtherEndpoints,
	Local,
}
