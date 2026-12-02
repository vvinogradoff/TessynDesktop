using System.Reflection;

namespace TessynDesktop.WPF.Infrastructure;

/// <summary>The running client's version (FR.35): <c>1.2.0.&lt;build&gt;</c>, read from the assembly; local builds are <c>1.2.0.0</c>.</summary>
/// <remarks>Created by Claude</remarks>
public static class AppVersion
{
	/// <summary>The four-part assembly version of <paramref name="assembly"/> (the entry assembly when null); null when it cannot be read.</summary>
	public static Version? Read(Assembly? assembly = null)
	{
		var version = (assembly ?? Assembly.GetEntryAssembly())?.GetName().Version;
		return version == null ? null : Normalize(version);
	}

	/// <summary>A version with all four parts (a missing part is 0), so <c>1.2.0</c> and <c>1.2.0.0</c> compare equal.</summary>
	public static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));

	/// <summary>FR.35: true when the version a daemon reports (<c>1.2.0.6+abc</c>) is known and below <paramref name="client"/>.</summary>
	public static bool IsOlder(string? daemonVersion, Version client)
	{
		var daemon = Parse(daemonVersion);
		return daemon != null && daemon < Normalize(client);
	}

	/// <summary>Parses <c>1.2.0.7</c>, <c>v1.2.0.7</c> or <c>1.2.0.7+abc1234</c> (a commit suffix is dropped); null when it is no version.</summary>
	public static Version? Parse(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
			return null;

		var trimmed = text.Trim();
		var plus = trimmed.IndexOf(Constants.Switch.CommitSeparator);
		if (plus >= 0)
			trimmed = trimmed[..plus];

		if (trimmed.StartsWith(Constants.Release.TagPrefix, StringComparison.OrdinalIgnoreCase))
			trimmed = trimmed[Constants.Release.TagPrefix.Length..];

		return Version.TryParse(trimmed, out var version) ? Normalize(version) : null;
	}
}
