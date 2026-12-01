namespace TessynDesktop.Services.ApiModels;

/// <summary>What <see cref="IApiModelGateway.ProcessAsync"/> sent. <paramref name="Detail"/> never holds a key, a token or the upstream query.</summary>
/// <param name="Status">The status sent to the client.</param>
/// <param name="Failure">Why there is no provider answer, or <see cref="ApiGatewayFailure.None"/>.</param>
/// <param name="Detail">A short, safe description of the failure.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ApiGatewayResult(int Status, ApiGatewayFailure Failure, string? Detail = null);
