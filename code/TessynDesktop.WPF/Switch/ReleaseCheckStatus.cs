namespace TessynDesktop.WPF.Switch;

/// <summary>How one look at the latest GitHub release ended.</summary>
/// <remarks>Created by Claude</remarks>
public enum ReleaseCheckStatus
{
	/// <summary>A usable release was read.</summary>
	Found,

	/// <summary>GitHub answered 304: the release is the one read before.</summary>
	NotModified,

	/// <summary>The release lacks the zip or its checksum, is no usable version, or its assets are not from the pinned repository.</summary>
	Unusable,

	/// <summary>No answer or an error answer (offline, rate limit, server error); never shown to the user.</summary>
	Failed,
}
