using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Serilog;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.Services;

/// <inheritdoc cref="IFileAccessService" />
/// <remarks>
/// Policy. Always: credential and token paths are refused (<see cref="FileAccessPolicy.IsDenied"/>), also behind a link. Relay only:
/// the type allowlist, the size caps, the per-call chunk cap and the mode (<see cref="FileAccessMode"/>); every relay read is logged.
/// A loopback client reads any file a handle points to. Created by Claude.
/// </remarks>
public sealed class FileAccessService : IFileAccessService
{
	private const int MaxUtf8SequenceBytes = 4;

	private readonly ILogger _log;
	private readonly ISessionRegistry _registry;
	private readonly IAttentionService _attention;
	private readonly ISessionEntryReader _entries;
	private readonly IAppSettingsService _settings;
	private readonly string _dataRoot;
	private readonly string[] _dataRoots;
	private readonly string[] _userProfiles;
	private readonly BroadDirectoryRules _broad;
	private readonly TimeProvider _time;
	private readonly IAttachmentService? _attachments;

	private readonly ConcurrentDictionary<string, PreviewHandle> _previews = new(StringComparer.Ordinal);

	private sealed record PreviewHandle(string NodeId, string FullPath, DateTimeOffset ExpiresUtc);

	public FileAccessService(
		ISessionRegistry registry,
		IAttentionService attention,
		ISessionEntryReader entries,
		IAppSettingsService settings,
		string? dataRoot = null,
		TimeProvider? time = null,
		ILogger? log = null,
		string? userProfile = null,
		IAttachmentService? attachments = null)
	{
		_attachments = attachments;
		var profile = userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		_registry  = registry;
		_attention = attention;
		_entries   = entries;
		_settings  = settings;
		_dataRoot  = dataRoot ?? Constants.DataRoot;
		_userProfiles = FileAccessPolicy.WithCanonical(profile);
		_dataRoots    = FileAccessPolicy.WithCanonical(_dataRoot);
		_broad        = new BroadDirectoryRules(_dataRoots, _userProfiles);
		_time      = time ?? TimeProvider.System;
		_log       = log ?? Log.ForContext<FileAccessService>();
	}

	// ── file.preview ─────────────────────────────────────────────────────────

	/// <inheritdoc />
	public FilePreviewResult Preview(string nodeId, string entryId, string path, TdcpTransport transport)
	{
		var node = RemoteSessionLookup.Require(_registry, nodeId);
		if (!EntryIds.TryParse(entryId, out var fileId, out var ordinal))
			throw new TdcpInvalidParamsException("'entryId' is not an entry id");

		// Only what the assistant wrote counts: a web caller authors user entries (session.send) and could make any path occur in one.
		var entry  = _entries.GetEntryById(node.FileName, fileId, ordinal);
		var wanted = path.Trim();
		if (wanted.Length == 0
		    || !string.Equals(entry.Role, Constants.SessionFile.RoleAssistant, StringComparison.OrdinalIgnoreCase)
		    || !OccursIn(entry.Content, wanted))
			throw new TdcpException("That path does not occur in the entry's text");

		return IssuePreview(node, wanted, transport);
	}

	/// <inheritdoc />
	public FilePreviewResult PreviewForItem(string nodeId, string itemId, string path, TdcpTransport transport)
	{
		var node = RemoteSessionLookup.Require(_registry, nodeId);
		var item = _attention.GetItems(node.NodeId).FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase))
		           ?? throw new TdcpException("No such Focus item");

		// Only the text the session wrote counts (title and body): the user's answer and the resolution note are not searched.
		var wanted = path.Trim();
		if (wanted.Length == 0 || !(OccursIn(item.Title, wanted) || OccursIn(item.Body, wanted)))
			throw new TdcpException("That path does not occur in the item's text");

		return IssuePreview(node, wanted, transport);
	}

	/// <summary>The checks and the handle shared by both variants, once the path is known to occur in the source text.</summary>
	private FilePreviewResult IssuePreview(SessionNodeModel node, string wanted, TdcpTransport transport)
	{
		// The lexical gate comes before the first filesystem call: a UNC path must never be touched, not even to see if it exists.
		if (!SafeFilePath.TryNormalize(wanted, node.WorkingDirectory, out var full, out var reason))
			throw new TdcpException($"Not a usable path: {reason}");

		if (SafeFilePath.HasNonLocalLink(full))
			throw new TdcpException("Not a usable path: a link on the path leads outside the local drives");

		using var opened = SafeFilePath.Open(full) ?? throw new TdcpException("File not found");
		Authorize(full, opened, node.NodeId, node.WorkingDirectory, transport, grantedByRef: false, "preview");

		PurgeExpired();
		var handle = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
		_previews[handle] = new PreviewHandle(node.NodeId, full, _time.GetUtcNow() + Constants.FileAccess.PreviewHandleLifetime);

		var (_, mime) = FileAccessPolicy.Classify(full);
		// Only the local desktop client learns the resolved path (FR.26.10): it opens the original in the OS default app. A relay client never does.
		var absolutePath = transport == TdcpTransport.Loopback ? full : null;
		return new FilePreviewResult(handle, Path.GetFileName(full), mime, opened.Length, opened.LastWriteUtc, absolutePath);
	}

	/// <summary>The path occurs in the text as written; slashes of both kinds are the same character, and case is ignored (Windows paths).</summary>
	private static bool OccursIn(string text, string path) =>
		text.Replace('/', '\\').Contains(path.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);

	// ── file.read ────────────────────────────────────────────────────────────

	/// <inheritdoc />
	public FileReadResult Read(string handle, long? offset, int? length, TdcpTransport transport)
	{
		if (offset is < 0)
			throw new TdcpInvalidParamsException("'offset' must not be negative");
		if (length is < 1)
			throw new TdcpInvalidParamsException("'length' must be at least 1");

		var (nodeId, storedPath, grantedByRef, isAttachment) = ResolveHandle(handle, transport);
		var workingDirectory = _registry.FindModelByNodeId(nodeId)?.WorkingDirectory ?? string.Empty;

		// A path from a ledger written by an older version is checked like any other before it touches the disk.
		if (!SafeFilePath.TryNormalize(storedPath, null, out var fullPath, out var reason))
			throw RefuseBeforeOpen(nodeId, storedPath, reason, transport);

		// A link that leads off the local drives is refused before anything is opened (an open would start the network connection).
		if (SafeFilePath.HasNonLocalLink(fullPath))
			throw RefuseBeforeOpen(nodeId, fullPath, "A link on the path leads outside the local drives.", transport);

		// One open: the policy, the size and the bytes all come from this handle.
		using var opened = SafeFilePath.Open(fullPath) ?? throw new TdcpException("File not found");
		if (isAttachment)
			RequireStoredAttachment(opened, nodeId, fullPath, transport);
		Authorize(fullPath, opened, nodeId, workingDirectory, transport, grantedByRef, "read");

		var settings = _settings.Settings.FileAccess;
		var (kind, mime) = FileAccessPolicy.Classify(fullPath);
		var relay    = transport == TdcpTransport.Relay;
		var cap      = relay ? Math.Max(1, settings.MaxRelayChunkBytes) : Constants.FileAccess.LoopbackChunkBytes;
		var want     = Math.Min(length ?? cap, cap);
		var size     = opened.Length;
		var start    = Math.Min(offset ?? 0, size);

		var (data, actualStart, count) = ReadChunk(opened.Stream, start, want, size, kind == FileTypeClass.Text);
		var eof  = actualStart + count >= size;
		var name = Path.GetFileName(fullPath);

		if (relay)
			_log.Information("Relay file.read {Name} bytes {Offset}+{Length} of {Size} (node {NodeId}, {Path})", name, actualStart, count, size, nodeId, opened.FinalPath);

		return new FileReadResult(
			name, mime, size, opened.LastWriteUtc,
			actualStart, count,
			kind == FileTypeClass.Text ? Constants.FileAccess.EncodingUtf8 : Constants.FileAccess.EncodingBase64,
			data, eof);
	}

	private (string NodeId, string FullPath, bool GrantedByRef, bool IsAttachment) ResolveHandle(string handle, TdcpTransport transport)
	{
		if (_previews.TryGetValue(handle, out var preview))
		{
			if (preview.ExpiresUtc > _time.GetUtcNow())
				return (preview.NodeId, preview.FullPath, false, false);

			_previews.TryRemove(handle, out _);
		}

		// An attachment is granted like a referenced file: the session's own upload, in the attachments folder of the data root.
		if (_attachments != null && _attachments.TryResolve(handle, out var attachmentNode, out var attachmentPath))
			return (attachmentNode, attachmentPath, true, true);

		// A client on this PC opens the files of closed items too (FR.23.29); the relay only until the grace period ends.
		var reference = _attention.FindFileRef(handle, includeClosed: transport == TdcpTransport.Loopback);
		if (reference is { Ref.AbsolutePath: { Length: > 0 } path })
			return (reference.Value.NodeId, path, true, false);

		throw new TdcpException(Constants.FileAccess.UnknownHandleMessage);
	}

	/// <summary>
	/// An attachment handle grants access without the mode check, so the open file must really be the stored attachment: its real path lies
	/// directly in <c>attachments\&lt;profile&gt;\&lt;node&gt;\</c> (a junction or symlink there leads elsewhere) and it has no second name.
	/// </summary>
	private void RequireStoredAttachment(OpenedFile opened, string nodeId, string fullPath, TdcpTransport transport)
	{
		string? reason = null;
		if (opened.LinkCount > 1)
			reason = "It is hard-linked under more than one name.";
		else if (_attachments == null || !_attachments.IsStoredAttachment(opened.FinalPath, nodeId))
			reason = "It is not stored in the attachments folder of its session.";

		if (reason == null)
			return;

		if (transport == TdcpTransport.Relay)
			_log.Warning("Relay file.read refused: {Reason} (node {NodeId}, {Path})", reason, nodeId, fullPath);

		throw new TdcpException(Constants.FileAccess.DeniedMessage + " " + reason);
	}

	private TdcpException RefuseBeforeOpen(string nodeId, string path, string reason, TdcpTransport transport)
	{
		if (transport == TdcpTransport.Relay)
			_log.Warning("Relay file access refused before opening: {Reason} (node {NodeId}, {Path})", reason, nodeId, path);

		return new TdcpException(Constants.FileAccess.DeniedMessage + " " + reason);
	}

	/// <summary>
	/// Applies the policy to an open file: every deny rule runs on the path as named and on the real path of the handle; the relay adds
	/// the type, size and mode rules. Throws <see cref="TdcpException"/> and, for the relay, logs the refusal.
	/// </summary>
	private void Authorize(string fullPath, OpenedFile opened, string nodeId, string workingDirectory, TdcpTransport transport, bool grantedByRef, string operation)
	{
		var reason = Check(fullPath, opened, nodeId, workingDirectory, transport, grantedByRef);
		if (reason == null)
			return;

		if (transport == TdcpTransport.Relay && operation == "preview")
			_log.Warning("Relay file.preview refused: {Reason} (node {NodeId}, {Path})", reason, nodeId, fullPath);
		else if (transport == TdcpTransport.Relay)
			_log.Warning("Relay file.read refused: {Reason} (node {NodeId}, {Path})", reason, nodeId, fullPath);

		throw new TdcpException(Constants.FileAccess.DeniedMessage + " " + reason);
	}

	private string? Check(string fullPath, OpenedFile opened, string nodeId, string workingDirectory, TdcpTransport transport, bool grantedByRef)
	{
		var relay = transport == TdcpTransport.Relay;
		if (opened.FinalPath.Length == 0)
			return "It leads outside the local drives.";

		var referenced = grantedByRef || IsReferenced(nodeId, fullPath, opened.FinalPath);
		if (FileAccessPolicy.IsDeniedOpened(fullPath, opened.FinalPath, opened.LinkCount, referenced, _dataRoots, _userProfiles, relay))
			return relay ? "It is a credential, key or token file, or app data." : "It is a credential, key or token file.";

		if (!relay)
			return null;

		if (opened.LinkCount > 1)
			return "It is hard-linked under more than one name.";

		var settings = _settings.Settings.FileAccess;
		var (kind, _) = FileAccessPolicy.Classify(opened.FinalPath);
		var cap = kind switch
		{
			FileTypeClass.Text  => settings.MaxTextFileBytes,
			FileTypeClass.Image => settings.MaxImageFileBytes,
			FileTypeClass.Pdf   => settings.MaxPdfFileBytes,
			FileTypeClass.Video => settings.MaxVideoFileBytes,
			_ => 0,
		};
		if (kind == FileTypeClass.Other || FileAccessPolicy.IsRefusedOnRelay(opened.FinalPath))
			return "Its type is not on the allowlist (md, txt, code, json, images, video, pdf).";
		if (opened.Length > cap)
			return $"It is larger than the {cap} byte limit for its type.";

		if (referenced)
			return null;

		// A working directory that is too broad (a drive root, the profile or a parent of it, the data root) grants nothing, however it got
		// into the tree: only referenced files and attachments are readable from such a session (J1 review T1).
		if (settings.Mode == FileAccessMode.WorkingDirectory && !_broad.IsTooBroad(workingDirectory) && IsUnder(workingDirectory, opened.FinalPath))
			return null;

		return "Only files a Focus item references can be read remotely.";
	}

	private bool IsReferenced(string nodeId, string fullPath, string finalPath) =>
		_attention.GetActiveFileRefs(nodeId).Any(r =>
			string.Equals(r.AbsolutePath, fullPath, StringComparison.OrdinalIgnoreCase)
			|| string.Equals(r.AbsolutePath, finalPath, StringComparison.OrdinalIgnoreCase));

	private static bool IsUnder(string directory, string fullPath)
	{
		if (!SafeFilePath.TryNormalize(directory, null, out var root, out _))
			return false;

		return fullPath.StartsWith(root.TrimEnd('\\') + '\\', StringComparison.OrdinalIgnoreCase);
	}

	private void PurgeExpired()
	{
		if (_previews.Count < Constants.FileAccess.MaxPreviewHandles)
			return;

		var now = _time.GetUtcNow();
		foreach (var pair in _previews.Where(p => p.Value.ExpiresUtc <= now).ToList())
			_previews.TryRemove(pair.Key, out _);

		// Still full: drop the oldest.
		while (_previews.Count >= Constants.FileAccess.MaxPreviewHandles)
		{
			var oldest = _previews.MinBy(p => p.Value.ExpiresUtc);
			if (oldest.Key == null || !_previews.TryRemove(oldest.Key, out _))
				break;
		}
	}

	// ── chunk reading ────────────────────────────────────────────────────────

	/// <summary>
	/// Reads up to <paramref name="want"/> bytes at <paramref name="start"/>. For text the chunk is moved onto UTF-8 character
	/// boundaries (forward at the start, back at the end unless it reaches the end of the file), so the next chunk begins at
	/// <c>offset + length</c> and no character is cut.
	/// </summary>
	private static (string Data, long Offset, int Count) ReadChunk(FileStream stream, long start, int want, long fileLength, bool text)
	{
		var extra  = text ? MaxUtf8SequenceBytes : 0;
		var buffer = new byte[(int)Math.Min((long)want + extra, Math.Max(0, fileLength - start))];
		stream.Seek(start, SeekOrigin.Begin);
		var read = 0;
		while (read < buffer.Length)
		{
			var n = stream.Read(buffer, read, buffer.Length - read);
			if (n == 0)
				break;
			read += n;
		}

		if (!text)
			return (Convert.ToBase64String(buffer, 0, Math.Min(read, want)), start, Math.Min(read, want));

		var skip = 0;
		while (start > 0 && skip < read && skip < MaxUtf8SequenceBytes - 1 && (buffer[skip] & 0xC0) == 0x80)
			skip++;

		var end = Math.Min(read, skip + want);
		if (start + end < fileLength && end > skip)
		{
			var cut = TrimPartialCharacter(buffer, skip, end);
			// A chunk smaller than its first character still returns that whole character, so a client always makes progress.
			end = cut > skip ? cut : Math.Min(read, skip + CharacterLength(buffer[skip]));
		}

		return (Encoding.UTF8.GetString(buffer, skip, end - skip), start + skip, end - skip);
	}

	/// <summary>The end index that drops a UTF-8 character cut off at <paramref name="end"/> (unchanged when the last one is complete).</summary>
	private static int TrimPartialCharacter(byte[] buffer, int from, int end)
	{
		var i = end - 1;
		var back = 0;
		while (i > from && (buffer[i] & 0xC0) == 0x80 && back < MaxUtf8SequenceBytes - 1)
		{
			i--;
			back++;
		}

		return end - i < CharacterLength(buffer[i]) ? i : end;
	}

	private static int CharacterLength(byte lead) => lead >= 0xF0 ? 4 : lead >= 0xE0 ? 3 : lead >= 0xC0 ? 2 : 1;
}
