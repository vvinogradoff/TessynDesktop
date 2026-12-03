using System;
using System.IO;
using System.Text;
using Serilog;

namespace TessynDesktop.Services;

/// <summary>
/// Files a long orchestration result under <c>&lt;working dir&gt;\.tessyn-results\</c> and gives back its head with a marker naming the file
/// (FR.15.21 detail cap, FR.15.22 mailbox budget). A failed write never loses the result: the full text is given back instead.
/// </summary>
/// <remarks>Created by Claude</remarks>
public static class OrchestrationResultSpill
{
	private static readonly ILogger _log = Log.ForContext(typeof(OrchestrationResultSpill));
	private static readonly UTF8Encoding _utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

	/// <summary>
	/// When <paramref name="fullText"/> is longer than <paramref name="headChars"/>, writes it to a new file in the results folder of
	/// <paramref name="workingDirectory"/> and returns true with <paramref name="inlineText"/> = its first <paramref name="headChars"/> characters,
	/// a line break and the marker of FR.15.21. Otherwise (short text, no directory, or a failed write) returns false with the text unchanged.
	/// </summary>
	public static bool TrySpill(
		string? workingDirectory, string workerName, string fullText, int headChars,
		out string inlineText, out string relativePath, TimeProvider? clock = null)
	{
		inlineText   = fullText;
		relativePath = string.Empty;

		if (fullText.Length <= headChars || string.IsNullOrWhiteSpace(workingDirectory))
			return false;

		string fullPath;
		try
		{
			var folder = Path.Combine(workingDirectory, Constants.Agent.ResultsFolderName);
			Directory.CreateDirectory(folder);
			fullPath = WriteNewFile(folder, BuildBaseName(workerName, (clock ?? TimeProvider.System).GetUtcNow()), fullText);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			_log.Warning(ex, "Could not file the result of '{Name}' ({Chars} chars) under {Dir}; it is kept in full", workerName, fullText.Length, workingDirectory);
			return false;
		}

		relativePath = Constants.Agent.ResultsFolderName + "/" + Path.GetFileName(fullPath);
		inlineText   = fullText[..headChars] + "\n" + string.Format(Constants.Agent.ResultFiledMarkerFormat, relativePath);
		_log.Information("Result of '{Name}' capped: {Full} chars -> {Inline} chars, full text in {Path}",
			workerName, fullText.Length, inlineText.Length, fullPath);
		return true;
	}

	/// <summary>
	/// The worker-name part of a file name: letters, digits, '-' and '_' kept, each whitespace run one '-', everything else dropped, at most 60
	/// characters, <c>result</c> when nothing is left (FR.15.21).
	/// </summary>
	public static string SanitizeName(string? name)
	{
		var sb = new StringBuilder();
		var pendingDash = false;
		foreach (var c in name ?? string.Empty)
		{
			if (char.IsWhiteSpace(c))
			{
				pendingDash = sb.Length > 0;
				continue;
			}
			if (!(char.IsLetterOrDigit(c) || c is '-' or '_'))
				continue;

			if (pendingDash)
				sb.Append('-');
			pendingDash = false;
			sb.Append(c);
		}

		var result = sb.Length > Constants.Agent.ResultFileNameMaxChars
			? sb.ToString(0, Constants.Agent.ResultFileNameMaxChars)
			: sb.ToString();
		return result.Length == 0 ? Constants.Agent.ResultFileFallbackName : result;
	}

	private static string BuildBaseName(string workerName, DateTimeOffset utcNow) =>
		SanitizeName(workerName) + "-" + utcNow.UtcDateTime.ToString(Constants.Agent.ResultFileTimestampFormat, System.Globalization.CultureInfo.InvariantCulture);

	/// <summary>Creates <c>&lt;base&gt;.md</c>, or <c>&lt;base&gt;-2.md</c>, <c>-3</c>, … when taken; never overwrites a file.</summary>
	private static string WriteNewFile(string folder, string baseName, string text)
	{
		for (var n = 1; ; n++)
		{
			var path = Path.Combine(folder, (n == 1 ? baseName : $"{baseName}-{n}") + ".md");
			try
			{
				using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
				using var writer = new StreamWriter(stream, _utf8NoBom);
				writer.Write(text);
				return path;
			}
			catch (IOException) when (File.Exists(path) && n < 1_000)
			{
				// Taken (another result of the same worker in the same second): try the next suffix.
			}
		}
	}
}
