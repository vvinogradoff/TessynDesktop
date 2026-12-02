namespace TessynDesktop.WPF.Switch;

/// <summary>A GitHub release that holds the Windows zip and its checksum (FR.35).</summary>
/// <param name="Version">The four-part version from the tag (<c>v1.2.0.7</c>).</param>
/// <param name="Tag">The tag as GitHub names it.</param>
/// <param name="ZipName">The zip asset's file name.</param>
/// <param name="ZipUrl">Where the zip is downloaded from.</param>
/// <param name="Sha256Url">Where the zip's <c>.sha256</c> asset is downloaded from.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ReleaseInfo(Version Version, string Tag, string ZipName, string ZipUrl, string Sha256Url);
