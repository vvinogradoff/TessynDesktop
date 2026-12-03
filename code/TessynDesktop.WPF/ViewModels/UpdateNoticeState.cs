namespace TessynDesktop.WPF.ViewModels;

/// <summary>What the update notice says (FR.32.3 and FR.35).</summary>
/// <remarks>Created by Claude</remarks>
public enum UpdateNoticeState
{
	/// <summary>"A newer build is ready ... [Restart now]": a newer build of the source tree, or a release that is staged.</summary>
	Ready,

	/// <summary>"A new release is available (&lt;version&gt;). [Download and Install]"</summary>
	ReleaseAvailable,

	/// <summary>"Downloading &lt;version&gt;..." (no link).</summary>
	Downloading,

	/// <summary>"The download of &lt;version&gt; failed: &lt;reason&gt;. [Retry]"</summary>
	DownloadFailed,
}
