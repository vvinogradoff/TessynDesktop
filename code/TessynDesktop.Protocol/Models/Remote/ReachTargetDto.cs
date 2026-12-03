namespace TessynDesktop.Models.Remote;

/// <summary>Wire form of a reach table column (FR.16.16): <c>claude</c>, <c>gpt</c>, <c>apiSameEndpoint</c>, <c>apiOtherEndpoints</c>, <c>local</c>. Same member names as the daemon's <c>ReachTarget</c>.</summary>
/// <remarks>Created by Claude</remarks>
public enum ReachTargetDto
{
	Claude,
	Gpt,
	ApiSameEndpoint,
	ApiOtherEndpoints,
	Local,
}
