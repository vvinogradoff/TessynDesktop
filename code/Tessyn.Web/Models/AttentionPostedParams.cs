namespace Tessyn.Web.Models;

/// <summary>Params of the daemon notification <c>attention.posted</c> (no body, no paths).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AttentionPostedParams
{
	public string? NodeId { get; set; }
	public string? SessionName { get; set; }
	public string? ItemId { get; set; }
	public int Number { get; set; }
	public string? Kind { get; set; }
	public string? Title { get; set; }
}
