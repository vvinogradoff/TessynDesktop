namespace TessynDesktop.Models.Remote;

/// <summary>Wire form of a model domain kind in the reach table (FR.16.16): <c>claude</c>, <c>gpt</c>, <c>api</c>, <c>local</c>. Same member names as the daemon's <c>ModelDomainKind</c>.</summary>
/// <remarks>Created by Claude</remarks>
public enum ReachCallerDto
{
	Claude,
	Gpt,
	Api,
	Local,
}
