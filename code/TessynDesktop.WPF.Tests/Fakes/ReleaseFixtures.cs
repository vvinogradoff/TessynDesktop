using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace TessynDesktop.WPF.Tests.Fakes;

/// <summary>Builds what GitHub and a release zip look like for the FR.35 tests (nothing touches the network).</summary>
/// <remarks>Created by Claude</remarks>
public static class ReleaseFixtures
{
	public const string DownloadPrefix = "https://github.com/vvinogradoff/TessynDesktop/releases/download/";

	public static string ZipName(string version) => $"Tessyn-{version}-win-x64.zip";

	public static string ZipUrl(string version) => $"{DownloadPrefix}v{version}/{ZipName(version)}";

	/// <summary>The JSON of <c>releases/latest</c>.</summary>
	public static string ReleaseJson(string version, bool zip = true, bool sha = true, bool draft = false, bool prerelease = false, string? tag = null, string urlPrefix = DownloadPrefix)
	{
		var assets = new JsonArray();
		if (zip)
			assets.Add(new JsonObject { ["name"] = ZipName(version), ["browser_download_url"] = $"{urlPrefix}v{version}/{ZipName(version)}" });

		if (sha)
			assets.Add(new JsonObject { ["name"] = ZipName(version) + ".sha256", ["browser_download_url"] = $"{urlPrefix}v{version}/{ZipName(version)}.sha256" });

		return new JsonObject { ["tag_name"] = tag ?? "v" + version, ["draft"] = draft, ["prerelease"] = prerelease, ["assets"] = assets }.ToJsonString();
	}

	public static HttpResponseMessage Json(string json, string? etag = null)
	{
		var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
		if (etag != null)
			response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(etag);

		return response;
	}

	/// <summary>A zip with the given entries (name, text); a valid release holds <see cref="ValidEntries"/>.</summary>
	public static byte[] Zip(params (string Name, string Content)[] entries)
	{
		using var stream = new MemoryStream();
		using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
		{
			foreach (var (name, content) in entries)
			{
				var entry = archive.CreateEntry(name);
				using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
				writer.Write(content);
			}
		}

		return stream.ToArray();
	}

	public static (string Name, string Content)[] ValidEntries { get; } =
	[
		("TessynDesktop.WPF.exe", "client"),
		("TessynDesktop.WPF.dll", "client dll"),
		("host/TessynDesktop.exe", "host"),
		("host/TessynDesktop.dll", "host dll"),
		("LICENSE", "license"),
	];

	public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

	/// <summary>A handler that serves the release JSON, the zip and its checksum for <paramref name="version"/>; <paramref name="checksum"/> null = the real one of the zip.</summary>
	public static FakeHttpHandler Server(string version, byte[] zip, string? checksum = null, bool checksumMissing = false, Func<bool>? corrupt = null) => new(request =>
	{
		var url = request.RequestUri!.ToString();
		if (url == Constants.Release.LatestReleaseUrl)
			return Json(ReleaseJson(version), "\"etag-1\"");

		if (url == ZipUrl(version))
			return FakeHttpHandler.Ok(zip, "application/zip");

		if (url == ZipUrl(version) + ".sha256")
			return checksumMissing
				? new HttpResponseMessage(HttpStatusCode.NotFound)
				: FakeHttpHandler.Ok(Encoding.ASCII.GetBytes((corrupt?.Invoke() == true ? new string('0', 64) : checksum ?? Sha256(zip)) + "  " + ZipName(version) + "\n"), "text/plain");

		return new HttpResponseMessage(HttpStatusCode.NotFound);
	});
}
