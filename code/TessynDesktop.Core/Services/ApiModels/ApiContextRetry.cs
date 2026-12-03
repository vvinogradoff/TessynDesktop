namespace TessynDesktop.Services.ApiModels;

/// <summary>The one retry of a turn after a provider 400 (FR.34.34).</summary>
/// <param name="Body">The shortened request.</param>
/// <param name="DroppedMessages">How many messages were left out.</param>
/// <param name="TargetTokens">The target of the shortening; later requests of the turn are shortened to it too.</param>
/// <param name="Kind">The class of the 400 that led to the retry.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ApiContextRetry(byte[] Body, int DroppedMessages, double TargetTokens, ApiProviderRejectionKind Kind);
