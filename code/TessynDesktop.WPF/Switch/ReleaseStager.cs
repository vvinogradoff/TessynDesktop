using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace TessynDesktop.WPF.Switch;

/// <summary>
/// Downloads a release and makes it ready to install (FR.35): the zip goes to <c>updates\&lt;version&gt;\</c>, its SHA-256 is checked against the <c>.sha256</c> asset (a missing or
/// different checksum fails the release), the zip is unpacked into a fresh <c>staging</c> folder with every entry path checked against it (zip slip), the files a release must hold
/// are required, the zip is deleted and the pending-release marker is written. Runs on the caller's thread: the caller keeps it off the UI thread. Never throws except for cancellation.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ReleaseStager
{
	private const int CopyBufferBytes = 81920;

	private readonly HttpClient _http;
	private readonly PendingReleaseStore _store;
	private readonly ILogger _logger;

	public ReleaseStager(HttpClient http, PendingReleaseStore store, ILogger logger)
	{
		_http = http;
		_store = store;
		_logger = logger;
	}

	public async Task<ReleaseStageResult> StageAsync(ReleaseInfo release, CancellationToken cancellationToken)
	{
		var versionDirectory = _store.VersionDirectory(release.Version);
		try
		{
			DeleteDirectory(versionDirectory);
			Directory.CreateDirectory(versionDirectory);
			var zipPath = Path.Combine(versionDirectory, Constants.Release.ZipFileName);

			var expected = await ReadChecksumAsync(release.Sha256Url, cancellationToken);
			if (expected == null)
				return Fail(versionDirectory, release, Constants.Release.ReasonChecksumMissing);

			await DownloadAsync(release.ZipUrl, zipPath, cancellationToken);
			var actual = await ComputeSha256Async(zipPath, cancellationToken);
			if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
			{
				_logger.LogWarning("Release {Version}: the zip's SHA-256 {Actual} differs from the published {Expected}", release.Version, actual, expected);
				return Fail(versionDirectory, release, Constants.Release.ReasonChecksumMismatch);
			}

			var staging = _store.StagingDirectory(release.Version);
			var problem = Extract(zipPath, staging);
			if (problem != null)
				return Fail(versionDirectory, release, problem);

			File.Delete(zipPath);
			_store.Write(new PendingRelease(release.Version.ToString(), staging, PendingReleaseState.Staged));
			_logger.LogInformation("Release {Version} is staged in {Staging}", release.Version, staging);
			return ReleaseStageResult.Ok(staging);
		}
		catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException || ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
		{
			_logger.LogWarning(ex, "Release {Version} could not be staged", release.Version);
			var reason = ex is HttpRequestException or TaskCanceledException ? Constants.Release.ReasonNetwork : Constants.Release.ReasonDisk;
			return Fail(versionDirectory, release, reason);
		}
	}

	/// <summary>True when <paramref name="staging"/> still holds every file a release must hold (used before an install of a release staged earlier).</summary>
	public static bool IsComplete(string staging) =>
		Directory.Exists(staging) && Constants.Release.RequiredFiles.All(file => File.Exists(Path.Combine(staging, file)));

	private ReleaseStageResult Fail(string versionDirectory, ReleaseInfo release, string reason)
	{
		try
		{
			DeleteDirectory(versionDirectory);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogWarning(ex, "The partial download in {Folder} could not be deleted", versionDirectory);
		}

		_logger.LogWarning("Release {Version} was not staged: {Reason}", release.Version, reason);
		return ReleaseStageResult.Failed(reason);
	}

	/// <summary>The 64 hex digits of the checksum asset (<c>&lt;hash&gt; [*]&lt;name&gt;</c> or the hash alone); null when it holds none.</summary>
	private async Task<string?> ReadChecksumAsync(string url, CancellationToken cancellationToken)
	{
		using var request = new HttpRequestMessage(HttpMethod.Get, url);
		request.Headers.UserAgent.ParseAdd(Constants.Release.UserAgent);
		using var response = await _http.SendAsync(request, cancellationToken);
		if (!response.IsSuccessStatusCode)
			return null;

		var text = await response.Content.ReadAsStringAsync(cancellationToken);
		var first = text.Split([' ', '\t', '\r', '\n', '*'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
		return first is { Length: 64 } && first.All(Uri.IsHexDigit) ? first : null;
	}

	private async Task DownloadAsync(string url, string path, CancellationToken cancellationToken)
	{
		using var request = new HttpRequestMessage(HttpMethod.Get, url);
		request.Headers.UserAgent.ParseAdd(Constants.Release.UserAgent);
		using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
		response.EnsureSuccessStatusCode();
		await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
		await using var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, CopyBufferBytes, useAsync: true);
		await source.CopyToAsync(target, CopyBufferBytes, cancellationToken);
	}

	private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
	{
		await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferBytes, useAsync: true);
		return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
	}

	/// <summary>Unpacks into a fresh <paramref name="staging"/>; null when it worked, otherwise the reason. Every entry must land inside the folder.</summary>
	private static string? Extract(string zipPath, string staging)
	{
		var root = Path.GetFullPath(staging).TrimEnd('\\') + Path.DirectorySeparatorChar;
		DeleteDirectory(staging);
		Directory.CreateDirectory(staging);

		ZipArchive archive;
		try
		{
			archive = ZipFile.OpenRead(zipPath);
		}
		catch (InvalidDataException)
		{
			return Constants.Release.ReasonBadArchive;
		}

		using (archive)
		{
			var total = 0L;
			foreach (var entry in archive.Entries)
			{
				var target = Path.GetFullPath(Path.Combine(staging, entry.FullName));
				if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !string.Equals(target + Path.DirectorySeparatorChar, root, StringComparison.OrdinalIgnoreCase))
					return Constants.Release.ReasonUnsafeEntry;

				total += entry.Length;
				if (total > Constants.Release.MaxUncompressedBytes)
					return Constants.Release.ReasonTooLarge;
			}

			foreach (var entry in archive.Entries)
			{
				var target = Path.GetFullPath(Path.Combine(staging, entry.FullName));
				if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
				{
					Directory.CreateDirectory(target);
					continue;
				}

				Directory.CreateDirectory(Path.GetDirectoryName(target)!);
				entry.ExtractToFile(target, overwrite: false);
			}
		}

		var missing = Constants.Release.RequiredFiles.FirstOrDefault(file => !File.Exists(Path.Combine(staging, file)));
		return missing == null ? null : string.Format(Constants.Release.ReasonMissingFileFormat, missing);
	}

	private static void DeleteDirectory(string path)
	{
		if (Directory.Exists(path))
			Directory.Delete(path, recursive: true);
	}
}
