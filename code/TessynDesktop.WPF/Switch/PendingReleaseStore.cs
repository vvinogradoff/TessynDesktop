using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace TessynDesktop.WPF.Switch;

/// <summary>The one owner of <c>%AppData%\TessynDesktop\updates</c>: the version folders and the pending-release marker (FR.35). Never throws on a damaged or missing marker.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class PendingReleaseStore
{
	private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

	private readonly string _updatesDirectory;
	private readonly ILogger _logger;

	public PendingReleaseStore(string updatesDirectory, ILogger logger)
	{
		_updatesDirectory = updatesDirectory;
		_logger = logger;
	}

	public string MarkerPath => Path.Combine(_updatesDirectory, Constants.Release.PendingMarkerFileName);

	/// <summary>The folder of one release's download and staging.</summary>
	public string VersionDirectory(Version version) => Path.Combine(_updatesDirectory, version.ToString());

	public string StagingDirectory(Version version) => Path.Combine(VersionDirectory(version), Constants.Release.StagingFolderName);

	/// <summary>The marker; null when there is none or it cannot be read (a damaged marker is deleted).</summary>
	public PendingRelease? Read()
	{
		try
		{
			if (!File.Exists(MarkerPath))
				return null;

			var marker = JsonSerializer.Deserialize<PendingRelease>(File.ReadAllText(MarkerPath), Json);
			if (marker != null && !string.IsNullOrWhiteSpace(marker.Version) && !string.IsNullOrWhiteSpace(marker.Staging))
				return marker;

			_logger.LogWarning("The pending-release marker is empty; it is deleted");
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			_logger.LogWarning(ex, "The pending-release marker cannot be read; it is deleted");
		}

		DeleteMarker();
		return null;
	}

	public void Write(PendingRelease marker)
	{
		Directory.CreateDirectory(_updatesDirectory);
		File.WriteAllText(MarkerPath, JsonSerializer.Serialize(marker, Json));
	}

	/// <summary>Deletes the marker, and with <paramref name="deleteVersionFolder"/> the whole version folder of the marker's staging (never a folder outside the updates folder).</summary>
	public void Clear(PendingRelease marker, bool deleteVersionFolder)
	{
		DeleteMarker();
		if (!deleteVersionFolder)
			return;

		try
		{
			var versionFolder = Path.GetDirectoryName(Path.GetFullPath(marker.Staging));
			var root = Path.GetFullPath(_updatesDirectory).TrimEnd('\\') + Path.DirectorySeparatorChar;
			if (versionFolder != null && Path.GetFullPath(versionFolder).StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(versionFolder))
				Directory.Delete(versionFolder, recursive: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogWarning(ex, "The staging folder {Staging} could not be deleted", marker.Staging);
		}
	}

	private void DeleteMarker()
	{
		try
		{
			File.Delete(MarkerPath);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogWarning(ex, "The pending-release marker could not be deleted");
		}
	}
}
