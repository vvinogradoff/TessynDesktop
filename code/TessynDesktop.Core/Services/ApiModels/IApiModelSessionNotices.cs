namespace TessynDesktop.Services.ApiModels;

/// <summary>Writes a gateway notice (FR.34.34, FR.34.35) as a SYSTEM entry of a session, the facility the agent tools use for their notes.</summary>
/// <remarks>Created by Claude</remarks>
public interface IApiModelSessionNotices
{
	/// <summary>Appends <paramref name="text"/> to the session of <paramref name="nodeId"/>. Never throws; an unknown node is ignored.</summary>
	void Post(string nodeId, string text);
}
