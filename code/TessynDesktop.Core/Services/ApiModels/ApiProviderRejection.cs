namespace TessynDesktop.Services.ApiModels;

/// <summary>A classified provider 400 (FR.34.34).</summary>
/// <param name="Kind">Context, Malformed or Unclear.</param>
/// <param name="StatedLimitTokens">The window the provider's message states (<c>maximum context length is 131072 tokens</c>), when it states one.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ApiProviderRejection(ApiProviderRejectionKind Kind, int? StatedLimitTokens);
