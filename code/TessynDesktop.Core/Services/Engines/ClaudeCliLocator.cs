using System;
using System.IO;
using System.Linq;

namespace TessynDesktop.Services;

/// <summary>
/// Tells whether the Claude CLI can be started (FR.33.21): the configured <c>ClaudePath</c> names an existing file (as written, or with
/// <c>.exe</c>, <c>.cmd</c>, <c>.bat</c>, <c>.com</c> added when it has no extension), or, for a bare name, such a file is in a folder of the PATH.
/// Only files are looked up; no process is started.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ClaudeCliLocator
{
	private readonly IClaudeLocatorEnvironment _environment;

	public ClaudeCliLocator(IClaudeLocatorEnvironment? environment = null)
	{
		_environment = environment ?? new ClaudeLocatorEnvironment();
	}

	/// <summary>The file the path resolves to, or null when there is none. A blank path means <see cref="Constants.ClaudeCli.DefaultPath"/>.</summary>
	public string? Locate(string? configuredPath)
	{
		var name = string.IsNullOrWhiteSpace(configuredPath) ? Constants.ClaudeCli.DefaultPath : configuredPath.Trim().Trim('"');

		if (HasDirectory(name))
			return Variants(name).FirstOrDefault(_environment.FileExists);

		var pathVariable = _environment.GetEnvironmentVariable(Constants.ClaudeCli.PathVariable) ?? string.Empty;
		foreach (var directory in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			string folder;
			try
			{
				folder = directory.Trim('"');
				if (folder.Length == 0)
					continue;
			}
			catch (ArgumentException)
			{
				continue;
			}

			foreach (var variant in Variants(name))
			{
				string candidate;
				try
				{
					candidate = Path.Combine(folder, variant);
				}
				catch (ArgumentException)
				{
					continue;
				}

				if (_environment.FileExists(candidate))
					return candidate;
			}
		}

		return null;
	}

	private static bool HasDirectory(string name) =>
		Path.IsPathRooted(name) || name.Contains(Path.DirectorySeparatorChar) || name.Contains(Path.AltDirectorySeparatorChar);

	/// <summary>
	/// The name as written when it has an extension; otherwise the name with each executable extension (an extensionless file, such as an npm
	/// shell shim, cannot be started on Windows).
	/// </summary>
	private static string[] Variants(string name) =>
		string.IsNullOrEmpty(Path.GetExtension(name))
			? [.. Constants.ClaudeCli.ExecutableExtensions.Select(e => name + e)]
			: [name];
}
