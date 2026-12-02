using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using TessynDesktop.WPF.Infrastructure;

namespace TessynDesktop.WPF.Switch;

/// <summary>
/// Reads the latest GitHub release (FR.35): <c>GET /repos/vvinogradoff/TessynDesktop/releases/latest</c> (drafts and pre-releases are never returned), with a generic User-Agent
/// and an ETag, so a repeated look is a 304 that costs no rate limit. Every error is answered with <see cref="ReleaseCheckStatus.Failed"/> and logged; nothing is thrown at the caller.
/// The <see cref="HttpClient"/> is injected (its handler is a seam for tests).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class GitHubReleaseChecker
{
	private static readonly Regex ZipPattern = new(Constants.Release.ZipAssetPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

	private readonly HttpClient _http;
	private readonly ILogger _logger;
	private string? _etag;
	private ReleaseInfo? _last;

	public GitHubReleaseChecker(HttpClient http, ILogger logger)
	{
		_http = http;
		_logger = logger;
	}

	public async Task<ReleaseCheckResult> CheckAsync(CancellationToken cancellationToken)
	{
		try
		{
			using var request = new HttpRequestMessage(HttpMethod.Get, Constants.Release.LatestReleaseUrl);
			request.Headers.UserAgent.Add(new ProductInfoHeaderValue(Constants.Release.UserAgent, null));
			request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(Constants.Release.AcceptMediaType));
			if (_etag != null && _last != null)
				request.Headers.TryAddWithoutValidation("If-None-Match", _etag);

			using var response = await _http.SendAsync(request, cancellationToken);
			if (response.StatusCode == HttpStatusCode.NotModified && _last != null)
				return new ReleaseCheckResult(ReleaseCheckStatus.NotModified, _last);

			if (!response.IsSuccessStatusCode)
			{
				_logger.LogInformation("Release check: GitHub answered {Status}", (int)response.StatusCode);
				return new ReleaseCheckResult(ReleaseCheckStatus.Failed, null);
			}

			var release = Parse(await response.Content.ReadAsStringAsync(cancellationToken));
			if (release == null)
				return new ReleaseCheckResult(ReleaseCheckStatus.Unusable, null);

			_last = release;
			_etag = response.Headers.ETag?.ToString();
			return new ReleaseCheckResult(ReleaseCheckStatus.Found, release);
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException && !cancellationToken.IsCancellationRequested)
		{
			_logger.LogInformation("Release check failed: {Message}", ex.Message);
			return new ReleaseCheckResult(ReleaseCheckStatus.Failed, null);
		}
	}

	/// <summary>The usable release in GitHub's answer; null (logged) when it is a draft or pre-release, has no version tag, or lacks the zip or its checksum.</summary>
	private ReleaseInfo? Parse(string json)
	{
		using var document = JsonDocument.Parse(json);
		var root = document.RootElement;
		if (Flag(root, "draft") || Flag(root, "prerelease"))
			return null;

		var tag = Text(root, "tag_name");
		var version = AppVersion.Parse(tag);
		if (tag == null || version == null || !tag.StartsWith(Constants.Release.TagPrefix, StringComparison.Ordinal))
		{
			_logger.LogInformation("Release check: the tag {Tag} is no version", tag);
			return null;
		}

		var assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
		{
			foreach (var asset in list.EnumerateArray())
			{
				var name = Text(asset, "name");
				var url = Text(asset, "browser_download_url");
				if (name != null && url != null && url.StartsWith(Constants.Release.AssetUrlPrefix, StringComparison.Ordinal))
					assets[name] = url;
			}
		}

		var zip = assets.Keys.FirstOrDefault(name => ZipPattern.IsMatch(name));
		if (zip == null || !assets.TryGetValue(zip + Constants.Release.Sha256Suffix, out var shaUrl))
		{
			_logger.LogInformation("Release check: {Tag} has no zip with a checksum; ignored", tag);
			return null;
		}

		return new ReleaseInfo(version, tag, zip, assets[zip], shaUrl);
	}

	private static bool Flag(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

	private static string? Text(JsonElement element, string name) =>
		element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
