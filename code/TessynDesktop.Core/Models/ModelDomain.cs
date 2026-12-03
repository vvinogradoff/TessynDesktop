using System;
using System.Globalization;

namespace TessynDesktop.Models;

/// <summary>
/// The model domain of a model id (FR.16.7): its kind and, for an API model, its endpoint (host plus key name).
/// Equality compares <see cref="Kind"/>, <see cref="Host"/> (ordinal) and <see cref="KeyName"/> (ignoring case: key names are unique ignoring case, FR.34.4).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ModelDomain : IEquatable<ModelDomain>
{
	public static ModelDomain Claude { get; } = new(ModelDomainKind.Claude, null, null, true);

	public static ModelDomain Gpt { get; } = new(ModelDomainKind.Gpt, null, null, true);

	/// <summary>A local model that Ollama lists.</summary>
	public static ModelDomain Local { get; } = new(ModelDomainKind.Local, null, null, true);

	/// <summary>A local id that is not in the Ollama list (FR.16.12).</summary>
	public static ModelDomain LocalUnavailable { get; } = new(ModelDomainKind.Local, null, null, false);

	private ModelDomain(ModelDomainKind kind, string? host, string? keyName, bool isAvailable)
	{
		Kind        = kind;
		Host        = host;
		KeyName     = keyName;
		IsAvailable = isAvailable;
	}

	/// <summary>An <c>api:</c> id the registry does not know: it has no endpoint and no reach row (FR.16.7, TC.DOM.03). Never equal to a registered endpoint.</summary>
	public static ModelDomain ApiUnregistered { get; } = new(ModelDomainKind.Api, null, null, true);

	/// <summary>An API domain; <paramref name="host"/> is lower-cased here, without the port.</summary>
	public static ModelDomain Api(string host, string keyName) =>
		new(ModelDomainKind.Api, host.ToLowerInvariant(), keyName, true);

	public ModelDomainKind Kind { get; }

	/// <summary>API only: the endpoint host, lower case, no port.</summary>
	public string? Host { get; }

	/// <summary>API only: the key name (<c>ApiKeyName</c>).</summary>
	public string? KeyName { get; }

	/// <summary>False only for a local id that is not in the Ollama list.</summary>
	public bool IsAvailable { get; }

	/// <summary>The FR.16.7 label used in texts.</summary>
	public string Label => Kind switch
	{
		ModelDomainKind.Claude => Constants.Orchestration.LabelClaude,
		ModelDomainKind.Gpt    => Constants.Orchestration.LabelGpt,
		ModelDomainKind.Local  => Constants.Orchestration.LabelLocal,
		_ when Host is null    => Constants.Orchestration.LabelApiAny,
		_                      => string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.LabelApiFormat, Host, KeyName),
	};

	/// <summary><c>claude</c>, <c>gpt</c>, <c>local</c> or <c>api:&lt;host&gt;#&lt;key name&gt;</c>.</summary>
	public string LogKey => Kind switch
	{
		ModelDomainKind.Claude => Constants.Orchestration.LogKeyClaude,
		ModelDomainKind.Gpt    => Constants.Orchestration.LogKeyGpt,
		ModelDomainKind.Local  => Constants.Orchestration.LogKeyLocal,
		_ when Host is null    => Constants.Orchestration.LogKeyApiUnregistered,
		_                      => string.Format(CultureInfo.InvariantCulture, Constants.Orchestration.LogKeyApiFormat, Host, KeyName),
	};

	public bool Equals(ModelDomain? other) =>
		other is not null
		&& Kind == other.Kind
		&& string.Equals(Host, other.Host, StringComparison.Ordinal)
		&& string.Equals(KeyName, other.KeyName, StringComparison.OrdinalIgnoreCase);

	public override bool Equals(object? obj) => Equals(obj as ModelDomain);

	public override int GetHashCode() =>
		HashCode.Combine(Kind, Host, KeyName is null ? null : KeyName.ToLowerInvariant());

	public override string ToString() => LogKey;
}
