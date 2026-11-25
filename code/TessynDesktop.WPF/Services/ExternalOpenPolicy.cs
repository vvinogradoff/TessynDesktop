using System.Globalization;

namespace TessynDesktop.WPF.Services;

/// <summary>What happens to a file the user asked to open in the system's default app.</summary>
/// <remarks>Created by Claude</remarks>
public enum ExternalOpenDecision
{
	/// <summary>The name is not acceptable (a control or spoofing character, an alternate data stream, a non-ASCII extension): nothing happens.</summary>
	Refused,

	/// <summary>The default app opens the file.</summary>
	Open,

	/// <summary>The file is a program, script or shortcut (or has no extension): it is not launched; its folder opens with the file selected.</summary>
	ShowInFolder,
}

/// <summary>
/// The only place that decides what happens to a file handed to the system ("Open in default app", FR.26.10). Every type may open in the default
/// app except the never-launched list of programs, scripts and shortcuts (<see cref="Constants.FileTypes.NeverLaunched"/>): such a file is shown in its
/// folder instead, unless the user listed its extension in a preview group with "OS default" on (<c>lifted</c>). The name is judged the way Windows will
/// resolve it: trailing dots and spaces are dropped, alternate data streams are refused. A name with a control, format (right-to-left override,
/// zero-width), private-use or surrogate character, or a non-ASCII extension, is refused (V8); the extension is compared ordinal and
/// case-insensitively on the raw text, never through culture or invariant lowering.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ExternalOpenPolicy
{
	private const char Replacement = '�';
	private static readonly char[] Separators = ['\\', '/'];
	private static readonly char[] ForbiddenInName = ['<', '>', '"', '|', '?', '*', ':'];

	/// <summary>True when the default app may open a file with this name or path (an acceptable name that is not on the never-launched list).</summary>
	public bool IsAllowed(string? fileNameOrPath) => Decide(fileNameOrPath) == ExternalOpenDecision.Open;

	/// <summary>What to do with a file of this name or path; <paramref name="lifted"/> is true when a preview group with "OS default" lists its extension.</summary>
	public ExternalOpenDecision Decide(string? fileNameOrPath, bool lifted = false)
	{
		var name = AcceptableName(fileNameOrPath);
		if (name == null)
			return ExternalOpenDecision.Refused;

		var extension = ExtensionOfName(name, out var nonAscii);
		if (nonAscii)
			return ExternalOpenDecision.Refused;

		if (extension == null)
			return ExternalOpenDecision.ShowInFolder;

		return !lifted && Constants.FileTypes.NeverLaunched.Contains(extension) ? ExternalOpenDecision.ShowInFolder : ExternalOpenDecision.Open;
	}

	/// <summary>The extension Windows would resolve for this name (as written, with the dot), or null when the name is not acceptable or has none.</summary>
	public string? ExtensionOf(string? fileNameOrPath)
	{
		var name = AcceptableName(fileNameOrPath);
		if (name == null)
			return null;

		var extension = ExtensionOfName(name, out var nonAscii);
		return nonAscii ? null : extension;
	}

	/// <summary>The last path segment, or null when it is empty or holds a character that cannot be in a real file name or that spoofs one.</summary>
	private string? AcceptableName(string? fileNameOrPath)
	{
		if (string.IsNullOrWhiteSpace(fileNameOrPath))
			return null;

		var name = fileNameOrPath[(fileNameOrPath.LastIndexOfAny(Separators) + 1)..];
		return name.IndexOfAny(ForbiddenInName) >= 0 || name.Any(IsSpoofingCharacter) ? null : name;
	}

	private static string? ExtensionOfName(string name, out bool nonAscii)
	{
		nonAscii = false;

		// Windows ignores trailing dots and spaces ("run.exe." is run.exe).
		name = name.TrimEnd('.', ' ');
		var dot = name.LastIndexOf('.');
		if (dot <= 0 || dot == name.Length - 1)
			return null;

		var extension = name[dot..];
		nonAscii = extension.Any(c => c > 127);
		return nonAscii ? null : extension;
	}

	/// <summary>The name for titles and labels: spoofing characters (see above) are shown as U+FFFD, so the visible extension is the real one.</summary>
	public string DisplayName(string name) => string.Concat(name.Select(c => IsSpoofingCharacter(c) ? Replacement : c));

	/// <summary>True for a control, format (Cf), private-use (Co) or surrogate (Cs) character.</summary>
	public bool IsSpoofingCharacter(char c) =>
		char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate;
}
