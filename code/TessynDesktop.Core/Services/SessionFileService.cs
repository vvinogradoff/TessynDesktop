using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <remarks>Created by Claude</remarks>
public sealed class SessionFileService : ISessionFileService
{
	private readonly IAppSettingsService _appSettings;

	// Entries come from several threads (the running turn, Send now, Stop, Focus items); the file is opened for one writer at a time.
	private readonly object _appendLock = new();

	public SessionFileService(IAppSettingsService appSettings)
	{
		_appSettings = appSettings;
	}

	public event EventHandler<SessionEntryAppendedEventArgs>? EntryAppended;

	public event EventHandler<SessionTurnCompletedEventArgs>? TurnCompleted;

	public event EventHandler<SessionFileRewrittenEventArgs>? SessionFileRewritten;

	public event EventHandler<SessionFileDeletedEventArgs>? SessionFileDeleted;

	private void NotifyRewritten(string fileName) =>
		SessionFileRewritten?.Invoke(this, new SessionFileRewrittenEventArgs { FileName = fileName });

	public void NotifyTurnCompleted(string fileName, bool cancelled, string? errorText) =>
		NotifyTurnCompleted(fileName, cancelled, errorText, turnId: null);

	public void NotifyTurnCompleted(string fileName, bool cancelled, string? errorText, string? turnId) =>
		TurnCompleted?.Invoke(this, new SessionTurnCompletedEventArgs
		{
			FileName  = fileName,
			Cancelled = cancelled,
			ErrorText = errorText,
			TurnId    = turnId,
		});

	public string CreateSessionFile()
	{
		var timestamp = DateTime.UtcNow.ToString(Constants.SessionFileNameDateFormat);
		var suffix = GenerateRandomSuffix();
		var fileName = $"{timestamp}-{suffix}{Constants.SessionFileExtension}";
		var fullPath = GetFullPath(fileName);
		File.WriteAllText(fullPath, string.Empty, Encoding.UTF8);
		return fileName;
	}

	public void AppendMessage(string fileName, string role, string content, string? profileName = null, string? modelId = null, string? effort = null, string? source = null)
	{
		var timestamp = DateTimeOffset.UtcNow;
		var entry = BuildEntryText(timestamp, role, content, profileName, modelId, effort, source);
		AppendToFile(fileName, entry);

		EntryAppended?.Invoke(this, new SessionEntryAppendedEventArgs
		{
			FileName = fileName,
			Entry = new SessionEntryModel
			{
				Timestamp = timestamp,
				Role = role,
				Content = content,
				ProfileName = profileName,
				ModelId = modelId,
				Effort = effort,
				Source = EntrySources.Stored(role, source),
			},
		});
	}

	public void AppendCompactionSeparator(string fileName)
	{
		var timestamp = DateTimeOffset.UtcNow;
		var header = FormatHeader(timestamp, Constants.SessionFile.RoleCompaction);
		AppendToFile(fileName, header + Environment.NewLine);

		EntryAppended?.Invoke(this, new SessionEntryAppendedEventArgs
		{
			FileName = fileName,
			Entry = new SessionEntryModel
			{
				Timestamp = timestamp,
				Role = Constants.SessionFile.RoleCompaction,
				Content = string.Empty,
			},
		});
	}

	public IReadOnlyList<SessionEntryModel> ReadEntries(string fileName)
	{
		var fullPath = GetFullPath(fileName);
		if (!File.Exists(fullPath))
			return [];

		// A running session holds its file open for writing; FileShare.ReadWrite lets us read alongside it.
		var lines = new List<string>();
		using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
		using (var reader = new StreamReader(stream, Encoding.UTF8))
		{
			while (reader.ReadLine() is { } line)
				lines.Add(line);
		}
		return ParseEntries(lines.ToArray());
	}

	public IReadOnlyList<SessionEntryModel> ReadTailEntries(string fileName, int maxBytes)
	{
		var fullPath = GetFullPath(fileName);
		if (!File.Exists(fullPath))
			return [];

		var lines = new List<string>();
		using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
		{
			// Start one byte early: if that byte is a line break the window begins exactly at a line start, otherwise the
			// first (partial) line is dropped below. Bytes of a split multi-byte character fall inside that dropped line.
			var cut = stream.Length > maxBytes;
			if (cut)
				stream.Seek(stream.Length - maxBytes - 1, SeekOrigin.Begin);

			using var reader = new StreamReader(stream, Encoding.UTF8);
			if (cut)
				reader.ReadLine();

			while (reader.ReadLine() is { } line)
				lines.Add(line);
		}
		return ParseEntries(lines.ToArray());
	}

	public IReadOnlyList<SessionEntryModel> ReadEntriesFrom(string fileName, long startOffset)
	{
		var fullPath = GetFullPath(fileName);
		if (!File.Exists(fullPath))
			return [];

		var lines = new List<string>();
		using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
		{
			if (stream.Length <= startOffset)
				return [];

			// Same trick as ReadTailEntries: start one byte early so a line break there leaves the window at a line start.
			var cut = startOffset > 0;
			stream.Seek(cut ? startOffset - 1 : 0, SeekOrigin.Begin);

			using var reader = new StreamReader(stream, Encoding.UTF8);
			if (cut)
				reader.ReadLine();

			while (reader.ReadLine() is { } line)
				lines.Add(line);
		}
		return ParseEntries(lines.ToArray());
	}

	public SessionFileStampModel? GetFileStamp(string fileName)
	{
		var info = new FileInfo(GetFullPath(fileName));
		if (!info.Exists)
			return null;

		return new SessionFileStampModel(info.Length, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero));
	}

	public bool SessionFileExists(string fileName)
		=> File.Exists(GetFullPath(fileName));

	public DateTimeOffset? GetLastWriteTimeUtc(string fileName)
	{
		var info = new FileInfo(GetFullPath(fileName));
		if (!info.Exists)
			return null;

		return new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
	}

	public void DeleteSessionFile(string fileName)
	{
		var fullPath = GetFullPath(fileName);
		if (File.Exists(fullPath))
			File.Delete(fullPath);

		// Also for a file that was already gone: it clears an orphaned index sidecar.
		SessionFileDeleted?.Invoke(this, new SessionFileDeletedEventArgs { FileName = fileName });
	}

	/// <summary>Attempts of <see cref="MoveOverWithRetry"/> and the first pause between them (doubled each time).</summary>
	private const int MoveAttempts = 6;
	private const int MoveFirstPauseMs = 20;

	/// <summary>
	/// Replaces <paramref name="target"/> with <paramref name="temp"/>. Windows refuses while a reader (index rebuild, page read,
	/// antivirus) has the target open without delete sharing, so a brief collision is retried with a growing pause (review B2).
	/// </summary>
	private static void MoveOverWithRetry(string temp, string target)
	{
		var pause = MoveFirstPauseMs;
		for (var attempt = 1; ; attempt++)
		{
			try
			{
				File.Move(temp, target, overwrite: true);
				return;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < MoveAttempts)
			{
				System.Threading.Thread.Sleep(pause);
				pause *= 2;
			}
		}
	}

	public void RewriteSessionFile(string fileName, string content)
	{
		var fullPath = GetFullPath(fileName);
		var tmpPath = fullPath + ".tmp";
		File.WriteAllText(tmpPath, content, Encoding.UTF8);
		MoveOverWithRetry(tmpPath, fullPath);
		NotifyRewritten(fileName);
	}

	public void WriteSessionFile(string fileName, IReadOnlyList<SessionEntryModel> entries)
	{
		var sb = new StringBuilder();
		foreach (var entry in entries)
		{
			if (entry.IsCompaction)
			{
				sb.AppendLine(FormatHeader(entry.Timestamp, Constants.SessionFile.RoleCompaction));
			}
			else
			{
				sb.AppendLine(FormatHeader(entry.Timestamp, entry.Role, entry.ProfileName, entry.ModelId, entry.Effort, entry.Source));
				sb.AppendLine(entry.Content);
				sb.AppendLine();
			}
		}

		var fullPath = GetFullPath(fileName);
		var tmpPath = fullPath + ".tmp";
		File.WriteAllText(tmpPath, sb.ToString(), Encoding.UTF8);
		MoveOverWithRetry(tmpPath, fullPath);
		NotifyRewritten(fileName);
	}

	public int RepairCorruptedCompactions()
	{
		var root = _appSettings.Settings.SessionFilesRoot;
		if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
			return 0;

		var repaired = 0;
		foreach (var filePath in Directory.GetFiles(root, $"*{Constants.SessionFileExtension}"))
		{
			try
			{
				// One read per file: this scans every session file at startup.
				var raw = File.ReadAllText(filePath, Encoding.UTF8);
				var content = raw.Trim();
				if (string.IsNullOrEmpty(content))
					continue;

				var lines = raw.ReplaceLineEndings("\n").Split('\n');
				var entries = ParseEntries(lines);

				// If the file has content but zero parseable entries, it's corrupted
				if (entries.Count > 0)
					continue;

				// Wrap the raw text with proper session headers
				var now = DateTimeOffset.UtcNow;
				var sb = new StringBuilder();
				sb.AppendLine(FormatHeader(now, Constants.SessionFile.RoleCompaction));
				sb.AppendLine(FormatHeader(now, Constants.SessionFile.RoleAssistant));
				sb.AppendLine(content);
				sb.AppendLine();

				var tmpPath = filePath + ".tmp";
				File.WriteAllText(tmpPath, sb.ToString(), Encoding.UTF8);
				MoveOverWithRetry(tmpPath, filePath);
				repaired++;
				NotifyRewritten(Path.GetFileName(filePath));
			}
			catch
			{
				// Skip files we can't process
			}
		}

		return repaired;
	}

	public string GetFullPath(string fileName)
		=> Path.Combine(_appSettings.Settings.SessionFilesRoot, fileName);

	private void AppendToFile(string fileName, string text)
	{
		var fullPath = GetFullPath(fileName);
		lock (_appendLock)
		{
			using var stream = new FileStream(fullPath, FileMode.Append, FileAccess.Write, FileShare.Read);
			using var writer = new StreamWriter(stream, Encoding.UTF8);
			writer.Write(text);
			writer.Flush();
			stream.Flush(flushToDisk: true);
		}
	}

	private static string BuildEntryText(DateTimeOffset timestamp, string role, string content, string? profileName = null, string? modelId = null, string? effort = null, string? source = null)
	{
		var sb = new StringBuilder();
		sb.AppendLine(FormatHeader(timestamp, role, profileName, modelId, effort, source));
		sb.AppendLine(content);
		sb.AppendLine();
		return sb.ToString();
	}

	private static string FormatHeader(DateTimeOffset timestamp, string role, string? profileName = null, string? modelId = null, string? effort = null, string? source = null)
	{
		var sb = new StringBuilder($"[{timestamp.ToString(Constants.SessionFile.TimestampFormat)}] {role}");
		if (profileName != null)
			sb.Append($" profile=\"{EscapeMetaValue(profileName)}\"");
		if (modelId != null)
			sb.Append($" model=\"{EscapeMetaValue(modelId)}\"");
		if (effort != null)
			sb.Append($" effort=\"{EscapeMetaValue(effort)}\"");
		if (source != null)
			sb.Append($" {Constants.SessionFile.MetaKeySource}=\"{EscapeMetaValue(source)}\"");
		return sb.ToString();
	}

	private static string EscapeMetaValue(string value) => value.Replace("\"", "'");

	internal static IReadOnlyList<SessionEntryModel> ParseEntries(string[] lines)
	{
		var entries = new List<SessionEntryModel>();
		var i = 0;

		while (i < lines.Length)
		{
			if (!TryParseHeader(lines[i], out var timestamp, out var role, out var rawMeta))
			{
				i++;
				continue;
			}

			i++;

			if (role == Constants.SessionFile.RoleCompaction)
			{
				entries.Add(new SessionEntryModel
				{
					Timestamp = timestamp,
					Role = role,
					Content = string.Empty,
				});
				continue;
			}

			var meta = ParseMetadata(rawMeta);
			meta.TryGetValue("profile", out var profileName);
			meta.TryGetValue("model", out var modelId);
			meta.TryGetValue("effort", out var effort);
			meta.TryGetValue(Constants.SessionFile.MetaKeySource, out var storedSource);

			var contentLines = new List<string>();
			while (i < lines.Length && !TryParseHeader(lines[i], out _, out _, out _))
			{
				contentLines.Add(lines[i]);
				i++;
			}

			// Trim trailing blank lines from content
			while (contentLines.Count > 0 && string.IsNullOrEmpty(contentLines[^1]))
				contentLines.RemoveAt(contentLines.Count - 1);

			var content = string.Join(Environment.NewLine, contentLines);
			entries.Add(new SessionEntryModel
			{
				Timestamp   = timestamp,
				Role        = role,
				Content     = content,
				ProfileName = profileName,
				ModelId     = modelId,
				Effort      = effort,
				Source      = EntrySources.Stored(role, storedSource),
			});
		}

		return entries;
	}

	internal static bool TryParseHeader(string line, out DateTimeOffset timestamp, out string role, out string rawMeta)
	{
		timestamp = default;
		role = string.Empty;
		rawMeta = string.Empty;

		if (!line.StartsWith('['))
			return false;

		var closeBracket = line.IndexOf(']');
		if (closeBracket < 0)
			return false;

		// "[timestamp] ROLE ..." — a header is never just "[timestamp]" and always has a space after the bracket.
		if (closeBracket + 2 > line.Length || line[closeBracket + 1] != ' ')
			return false;

		var timestampPart = line[1..closeBracket];
		if (!DateTimeOffset.TryParseExact(
				timestampPart,
				Constants.SessionFile.TimestampFormat,
				null,
				System.Globalization.DateTimeStyles.AssumeUniversal,
				out timestamp))
			return false;

		// Everything after "] ": first word is the role, the rest is key="value" metadata
		var afterBracket = line[(closeBracket + 2)..];
		var spaceIdx = afterBracket.IndexOf(' ');
		if (spaceIdx < 0)
		{
			role = afterBracket.Trim();
		}
		else
		{
			role = afterBracket[..spaceIdx];
			rawMeta = afterBracket[(spaceIdx + 1)..];
		}

		return !string.IsNullOrEmpty(role);
	}

	/// <summary>Parses space-delimited key="value" pairs from a header metadata string.</summary>
	internal static Dictionary<string, string> ParseMetadata(string rawMeta)
	{
		var result = new Dictionary<string, string>(StringComparer.Ordinal);
		if (string.IsNullOrWhiteSpace(rawMeta))
			return result;

		var i = 0;
		while (i < rawMeta.Length)
		{
			while (i < rawMeta.Length && char.IsWhiteSpace(rawMeta[i])) i++;
			var eqIndex = rawMeta.IndexOf('=', i);
			if (eqIndex < 0) break;
			var key = rawMeta[i..eqIndex].Trim();
			i = eqIndex + 1;
			if (i >= rawMeta.Length || rawMeta[i] != '"') break;
			i++;
			var closeQuote = rawMeta.IndexOf('"', i);
			if (closeQuote < 0) break;
			var value = rawMeta[i..closeQuote];
			i = closeQuote + 1;
			if (!string.IsNullOrEmpty(key))
				result[key] = value;
		}
		return result;
	}

	private static string GenerateRandomSuffix()
	{
		const string chars = "abcdefghijklmnopqrstuvwxyz";
		var result = new char[Constants.SessionFileNameRandomSuffixLength];
		var rng = Random.Shared;
		for (var i = 0; i < result.Length; i++)
			result[i] = chars[rng.Next(chars.Length)];
		return new string(result);
	}
}
