namespace TessynDesktop.Services.ApiModels;

/// <summary>What a gateway token entitles its holder to: one session node and one model id (FR.34.14).</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ApiGatewayGrant(string NodeId, string ModelId);
