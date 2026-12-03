namespace TessynDesktop.Services.ApiModels;

/// <summary>The class of a provider's HTTP 400 (FR.34.34).</summary>
/// <remarks>Created by Claude</remarks>
public enum ApiProviderRejectionKind
{
	/// <summary>The message names the context or the length: the request is too large.</summary>
	Context,

	/// <summary>The message names a part of the request: a shorter request would fail the same way.</summary>
	Malformed,

	/// <summary>Anything else (Venice's bare <c>Invalid request parameters</c>, an empty body). Retried only for a large request.</summary>
	Unclear,
}
