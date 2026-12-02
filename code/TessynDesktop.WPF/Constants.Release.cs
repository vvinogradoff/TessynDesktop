namespace TessynDesktop.WPF;

public static partial class Constants
{
	/// <summary>FR.35: the update source "GitHub releases" of an install that has no source tree (check, download, verify, stage, install).</summary>
	public static class Release
	{
		/// <summary>The one repository releases are read from; the asset addresses are pinned to it as well.</summary>
		public const string LatestReleaseUrl = "https://api.github.com/repos/vvinogradoff/TessynDesktop/releases/latest";

		public const string AssetUrlPrefix = "https://github.com/vvinogradoff/TessynDesktop/releases/download/";

		/// <summary>A generic client name: it carries nothing about the user.</summary>
		public const string UserAgent = "Tessyn-Updater";

		public const string AcceptMediaType = "application/vnd.github+json";

		/// <summary>The release zip: <c>Tessyn-&lt;version&gt;-win-x64.zip</c>; its checksum asset has the same name plus <see cref="Sha256Suffix"/>.</summary>
		public const string ZipAssetPattern = @"^Tessyn-.+-win-x64\.zip$";

		public const string Sha256Suffix = ".sha256";

		public const string TagPrefix = "v";

		/// <summary>At start, then this often (the unauthenticated API allows 60 requests an hour per address; a 304 does not count).</summary>
		public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

		public static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(15);

		/// <summary>The most a release zip may unpack to (a guard against a zip bomb).</summary>
		public const long MaxUncompressedBytes = 2L * 1024 * 1024 * 1024;

		public const string ZipFileName = "release.zip";

		public const string StagingFolderName = "staging";

		public const string PendingMarkerFileName = "pending-release.json";

		/// <summary>The files a release must hold, relative to its root, before it is accepted.</summary>
		public static readonly string[] RequiredFiles = [Switch.WpfExeName, Switch.HostFolderName + "\\" + Switch.HostExeName];

		/// <summary>FR.35: the notices of the banner. <c>{0}</c> is the version, <c>{1}</c> the reason.</summary>
		public const string AvailableFormat = "A new release is available ({0}).";

		public const string DownloadAndInstallText = "Download and Install";

		public const string DownloadingFormat = "Downloading {0}…";

		public const string FailedFormat = "The download of {0} failed: {1}.";

		public const string RetryText = "Retry";

		/// <summary>Why a download did not become a staged release (the <c>{1}</c> of <see cref="FailedFormat"/>).</summary>
		public const string ReasonNetwork = "the download did not complete";

		public const string ReasonChecksumMissing = "the checksum file could not be read";

		public const string ReasonChecksumMismatch = "the checksum does not match";

		public const string ReasonUnsafeEntry = "the archive holds an unsafe path";

		public const string ReasonTooLarge = "the archive is too large";

		public const string ReasonBadArchive = "the archive could not be read";

		public const string ReasonMissingFileFormat = "the archive lacks {0}";

		public const string ReasonDisk = "the files could not be written";
	}
}
