using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TessynDesktop.Models;
using Serilog;

namespace TessynDesktop.Services;

/// <summary>
/// Default <see cref="IAttentionService"/>: ledgers are loaded lazily from <see cref="AttentionLedgerStore"/>,
/// cached, and mutated under one lock. SYSTEM entries and <see cref="AttentionChanged"/> are emitted after
/// the lock is released.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class AttentionService : IAttentionService
{
	private static readonly ILogger _log = Log.ForContext<AttentionService>();

	private readonly AttentionLedgerStore _store;
	private readonly ISessionFileService  _fileService;
	private readonly TimeProvider         _time;

	private readonly object _lock = new();
	private readonly Dictionary<string, AttentionLedgerModel> _cache = new();
	private readonly Dictionary<string, string> _fileRefIndex = new(StringComparer.Ordinal);   // refId -> nodeId
	private bool _allLedgersIndexed;
	private volatile Func<string, bool>? _isRunInProgress;

	public void SetRunProgress(Func<string, bool> isRunInProgress) => _isRunInProgress = isRunInProgress;

	private volatile Func<string, string, int?>? _queuedAhead;

	public void SetQueuePositions(Func<string, string, int?> queuedAhead) => _queuedAhead = queuedAhead;

	public void ReopenByStop(string nodeId, IReadOnlyList<string> itemIds)
	{
		var changed = false;
		lock (_lock)
		{
			var ledger = LoadLocked(nodeId);
			foreach (var id in itemIds)
			{
				if (FindById(ledger, id) is not { Status: AttentionStatus.Answered } item)
					continue;

				item.Status     = AttentionStatus.Open;
				item.Answer     = null;
				item.ClosedUtc  = null;
				item.UpdatedUtc = _time.GetUtcNow();
				changed         = true;
			}

			if (changed)
				SaveLocked(ledger);
		}

		if (changed)
			RaiseChanged(nodeId);
	}

	/// <summary>FR.23.41: refreshes the derived in-progress flag of every item of the ledger from the live run status. Under <see cref="_lock"/>.</summary>
	private void StampLocked(AttentionLedgerModel ledger)
	{
		var probe = _isRunInProgress;
		var queued = _queuedAhead;
		foreach (var item in ledger.Items)
		{
			item.IsRunInProgress = probe != null && item.ElevatedRunId != null && probe(item.ElevatedRunId);
			item.QueuedAhead     = queued != null && item.Status == AttentionStatus.Open ? queued(ledger.NodeId, item.Id) : null;
		}
	}

	public event EventHandler<AttentionChangedEventArgs>? AttentionChanged;

	public event EventHandler<AttentionItemsCreatedEventArgs>? ItemsCreated;

	public AttentionService(AttentionLedgerStore store, ISessionFileService fileService)
		: this(store, fileService, TimeProvider.System)
	{
	}

	/// <summary>Constructor for testing: allows a controllable clock.</summary>
	public AttentionService(AttentionLedgerStore store, ISessionFileService fileService, TimeProvider time)
	{
		_store       = store;
		_fileService = fileService;
		_time        = time;
	}

	public IReadOnlyList<AttentionPostOutcomeModel> Post(SessionNodeModel node, IReadOnlyList<AttentionPostRequestModel> requests)
	{
		if (requests.Count == 0)
			return [];

		var outcomes = new List<AttentionPostOutcomeModel>();
		var entries  = new List<string>();
		var silent   = new HashSet<string>(StringComparer.Ordinal);

		lock (_lock)
		{
			var ledger = LoadLocked(node.NodeId);
			var now    = _time.GetUtcNow();

			foreach (var request in requests)
			{
				var item    = FindOpenMatch(ledger, request);
				var created = item == null;
				if (item == null)
				{
					item = new AttentionItemModel
					{
						Number     = ledger.NextNumber,
						Id         = Constants.Attention.IdPrefix + ledger.NextNumber,
						Source     = request.Source,
						CreatedUtc = now,
					};
					ledger.NextNumber++;
					ledger.Items.Add(item);
				}

				item.Kind           = request.Kind;
				item.Title          = request.Title;
				item.Body           = request.Body;
				item.Options        = request.Options.ToList();
				item.Recommendation = request.Recommendation;
				item.Questions      = request.Questions.Select(CopyQuestion).ToList();   // FR.23.33: a re-post replaces the whole questionnaire
				if (request.Refs.Count > 0)
				{
					item.Refs = request.Refs.Select(CopyRef).ToList();
					IndexFileRefsLocked(node.NodeId, item);
				}
				if (!string.IsNullOrWhiteSpace(request.Key))
					item.Key = request.Key;
				if (request.ElevatedRunId != null)
					item.ElevatedRunId = request.ElevatedRunId;
				item.UpdatedUtc = now;

				entries.Add(BuildPostEntry(item, created, request.SystemText));
				outcomes.Add(new AttentionPostOutcomeModel { Item = Copy(item), IsCreated = created });
				if (request.IsSilent)
					silent.Add(item.Id);
			}

			SaveLocked(ledger);
		}

		AppendEntries(node, entries);
		RaiseChanged(node.NodeId);
		RaiseCreated(node.NodeId, outcomes.Where(o => !silent.Contains(o.Item.Id)).ToList());
		return outcomes;
	}

	public AttentionResolveResultModel ResolveBySession(SessionNodeModel node, string itemId, AttentionStatus status, string? note)
	{
		if (status is not (AttentionStatus.Answered or AttentionStatus.Resolved))
			throw new ArgumentOutOfRangeException(nameof(status), status, "A session can only answer or resolve an item.");

		var text = Cut(note?.Trim() ?? string.Empty, Constants.Attention.MaxNoteLength);
		AttentionItemModel snapshot;

		lock (_lock)
		{
			var ledger = LoadLocked(node.NodeId);
			var item   = FindById(ledger, itemId);
			if (item == null)
				return new AttentionResolveResultModel { Outcome = AttentionResolveOutcome.Unknown };
			if (item.Status != AttentionStatus.Open)
				return new AttentionResolveResultModel { Outcome = AttentionResolveOutcome.AlreadyClosed, Item = Copy(item) };

			// FR.23.31: the card of an elevated run is closed by the run's own status, never by the session.
			if (item.ElevatedRunId != null)
				return new AttentionResolveResultModel { Outcome = AttentionResolveOutcome.ElevatedRun, Item = Copy(item) };

			var now = _time.GetUtcNow();
			item.Status     = status;
			item.UpdatedUtc = now;
			item.ClosedUtc  = now;
			if (status == AttentionStatus.Answered)
				item.Answer = text;
			else
				item.ResolutionNote = text;

			SaveLocked(ledger);
			snapshot = Copy(item);
		}

		var entry = string.Format(Constants.Attention.SystemClosedFormat, snapshot.Id, AttentionFormat.StatusName(status));
		AppendEntries(node, [text.Length == 0 ? entry : entry + " " + text]);
		RaiseChanged(node.NodeId);
		return new AttentionResolveResultModel { Outcome = AttentionResolveOutcome.Closed, Item = snapshot };
	}

	public int CloseElevatedRunItems(string nodeId, SessionNodeModel? node, string runId, string note)
	{
		var entries = new List<string>();

		lock (_lock)
		{
			var ledger = LoadLocked(nodeId);
			var now    = _time.GetUtcNow();
			foreach (var item in ledger.Items.Where(i => i.Status == AttentionStatus.Open && string.Equals(i.ElevatedRunId, runId, StringComparison.Ordinal)))
			{
				// Resolved, never Dismissed: the session gets the outcome as its own turn and must not also be told the user dismissed it (FR.23.31).
				item.Status         = AttentionStatus.Resolved;
				item.ResolutionNote = Cut(note, Constants.Attention.MaxNoteLength);
				item.UpdatedUtc     = now;
				item.ClosedUtc      = now;
				entries.Add(string.Format(Constants.Attention.SystemClosedFormat, item.Id, AttentionFormat.StatusName(AttentionStatus.Resolved)) + " " + item.ResolutionNote);
			}

			if (entries.Count == 0)
				return 0;

			SaveLocked(ledger);
		}

		if (node != null)
			AppendEntries(node, entries);
		RaiseChanged(nodeId);
		return entries.Count;
	}

	public void NotifyChanged(string nodeId) => RaiseChanged(nodeId);

	public IReadOnlyList<AttentionItemModel> GetItems(string nodeId)
	{
		lock (_lock)
		{
			var ledger = LoadLocked(nodeId);
			StampLocked(ledger);
			return AttentionOrdering.Sort(ledger.Items).Select(Copy).ToList();
		}
	}

	public bool IsLedgerReadable(string nodeId)
	{
		lock (_lock)
			return !LoadLocked(nodeId).WasUnreadable;
	}

	public AttentionSummaryModel GetSummary(string nodeId)
	{
		lock (_lock)
		{
			var ledger = LoadLocked(nodeId);
			StampLocked(ledger);

			// FR.23.41: an approved elevated run in progress is not waiting for the user, so neither badge counts it.
			var open = ledger.Items
				.Where(AttentionOrdering.IsCounted)
				.ToList();
			var counted = open.Where(i => i.Kind != AttentionKind.Decided).ToList();

			return new AttentionSummaryModel
			{
				OpenCount      = counted.Count,
				TopKind        = counted.Count == 0 ? null : counted.Min(i => i.Kind),
				AllOpenCount   = open.Count,
				AllOpenTopKind = open.Count == 0 ? null : open.Min(i => i.Kind),
			};
		}
	}

	public void MarkAnsweredByUser(string nodeId, IReadOnlyList<AttentionAnswerModel> answers)
	{
		var changed = false;

		lock (_lock)
		{
			var ledger = LoadLocked(nodeId);
			var now    = _time.GetUtcNow();

			foreach (var answer in answers)
			{
				var item = FindById(ledger, answer.ItemId);
				if (item is not { Status: AttentionStatus.Open })
					continue;

				item.Status     = AttentionStatus.Answered;
				item.Answer     = answer.Answer;
				item.UpdatedUtc = now;
				item.ClosedUtc  = now;
				changed         = true;
			}

			if (changed)
				SaveLocked(ledger);
		}

		if (changed)
			RaiseChanged(nodeId);
	}

	public bool CloseByUser(SessionNodeModel node, string itemId)
	{
		string entry;

		lock (_lock)
		{
			var ledger = LoadLocked(node.NodeId);
			var item   = FindById(ledger, itemId);
			if (item is not { Status: AttentionStatus.Open })
				return false;

			var now = _time.GetUtcNow();
			item.Status                = AttentionStatus.Dismissed;
			item.IsUserCloseUnreported = true;
			item.UpdatedUtc            = now;
			item.ClosedUtc             = now;

			SaveLocked(ledger);
			entry = string.Format(Constants.Attention.SystemDismissedByUserFormat, item.Id);
		}

		AppendEntries(node, [entry]);
		RaiseChanged(node.NodeId);
		return true;
	}

	public IReadOnlyList<AttentionItemModel> TakeUnreportedUserClosures(string nodeId)
	{
		lock (_lock)
		{
			var ledger = LoadLocked(nodeId);
			var taken  = ledger.Items
				.Where(i => i.IsUserCloseUnreported)
				.OrderBy(i => i.ClosedUtc)
				.ThenBy(i => i.Number)
				.ToList();
			if (taken.Count == 0)
				return [];

			var copies = taken.Select(Copy).ToList();
			foreach (var item in taken)
				item.IsUserCloseUnreported = false;

			SaveLocked(ledger);
			return copies;
		}
	}

	public (string NodeId, AttentionRefModel Ref)? FindFileRef(string refId, bool includeClosed)
	{
		lock (_lock)
		{
			if (!_allLedgersIndexed)
			{
				// Once: every ledger on disk, so a handle issued before a restart still resolves.
				foreach (var nodeId in _store.EnumerateNodeIds())
				{
					foreach (var item in LoadLocked(nodeId).Items)
						IndexFileRefsLocked(nodeId, item);
				}

				_allLedgersIndexed = true;
			}

			if (!_fileRefIndex.TryGetValue(refId, out var owner))
				return null;

			var now = _time.GetUtcNow();
			var holder = LoadLocked(owner).Items.FirstOrDefault(i =>
				i.Refs.Any(r => string.Equals(r.RefId, refId, StringComparison.Ordinal)));
			if (holder == null)
			{
				// The item is gone, or was re-posted without this file: the handle is dead, so the index forgets it.
				_fileRefIndex.Remove(refId);
				return null;
			}

			// A closed item keeps its index entry: the relay's grace period ends, a client on this PC still opens the file (FR.23.29).
			if (!includeClosed && !GrantsAccess(holder, now))
				return null;

			var found = holder.Refs.First(r => string.Equals(r.RefId, refId, StringComparison.Ordinal));
			return (owner, CopyRef(found));
		}
	}

	public IReadOnlyList<AttentionRefModel> GetActiveFileRefs(string nodeId)
	{
		lock (_lock)
		{
			var now = _time.GetUtcNow();
			return LoadLocked(nodeId).Items
				.Where(i => GrantsAccess(i, now))
				.SelectMany(i => i.Refs)
				.Where(r => r.Kind == Constants.Attention.RefKindFile)
				.Select(CopyRef)
				.ToList();
		}
	}

	/// <summary>An open item, or one closed within the grace period, still lets clients read its file references.</summary>
	private static bool GrantsAccess(AttentionItemModel item, DateTimeOffset now) =>
		item.Status == AttentionStatus.Open
		|| (item.ClosedUtc is { } closed && now - closed <= Constants.FileAccess.RefGracePeriod);

	private void IndexFileRefsLocked(string nodeId, AttentionItemModel item)
	{
		foreach (var r in item.Refs)
		{
			if (r.Kind == Constants.Attention.RefKindFile && !string.IsNullOrEmpty(r.RefId))
				_fileRefIndex[r.RefId] = nodeId;
		}
	}

	// ── Helpers ────────────────────────────────────────────────────────────────

	private AttentionLedgerModel LoadLocked(string nodeId)
	{
		if (_cache.TryGetValue(nodeId, out var cached))
			return cached;

		var ledger = _store.Load(nodeId);
		_cache[nodeId] = ledger;
		return ledger;
	}

	/// <summary>Saves the ledger; on failure the cache entry is dropped so the next call reloads the file's real state.</summary>
	private void SaveLocked(AttentionLedgerModel ledger)
	{
		try
		{
			_store.Save(ledger);
			ledger.WasUnreadable = false; // what is on disk now is a readable file
		}
		catch
		{
			_cache.Remove(ledger.NodeId);
			throw;
		}
	}

	private static AttentionItemModel? FindOpenMatch(AttentionLedgerModel ledger, AttentionPostRequestModel request)
	{
		var open = ledger.Items.Where(i => i.Status == AttentionStatus.Open).ToList();

		if (!string.IsNullOrWhiteSpace(request.Key))
		{
			var byKey = open.FirstOrDefault(i =>
				!string.IsNullOrWhiteSpace(i.Key) && string.Equals(i.Key, request.Key, StringComparison.OrdinalIgnoreCase));
			if (byKey != null)
				return byKey;
		}

		var title = NormalizeTitle(request.Title);
		return open.FirstOrDefault(i => string.Equals(NormalizeTitle(i.Title), title, StringComparison.OrdinalIgnoreCase));
	}

	private static string NormalizeTitle(string title) =>
		string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

	private static AttentionItemModel? FindById(AttentionLedgerModel ledger, string itemId)
	{
		var id = itemId.Trim();
		return ledger.Items.FirstOrDefault(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>FR.23.8 layout: first line, then body, Options and Recommendation lines when present. ASCII separators only.</summary>
	private static string BuildPostEntry(AttentionItemModel item, bool created, string? systemText = null)
	{
		var sb = new StringBuilder(string.Format(
			created ? Constants.Attention.SystemCreatedFormat : Constants.Attention.SystemUpdatedFormat,
			item.Id, AttentionFormat.KindName(item.Kind), systemText ?? item.Title));

		// FR.23.31: the SYSTEM entry of an elevated run carries the reason only, never the command or the body.
		if (systemText != null)
			return sb.ToString();

		if (item.Body.Length > 0)
			sb.Append('\n').Append(item.Body);
		foreach (var question in item.Questions)
			sb.Append('\n').Append(AttentionQuestionFormat.SessionLine(question));
		if (item.Options.Count > 0)
			sb.Append('\n').Append(Constants.Attention.SystemOptionsPrefix)
				.Append(string.Join(Constants.Attention.SystemOptionsSeparator, item.Options));
		if (!string.IsNullOrEmpty(item.Recommendation))
			sb.Append('\n').Append(Constants.Attention.SystemRecommendationPrefix).Append(item.Recommendation);

		return sb.ToString();
	}

	private void AppendEntries(SessionNodeModel node, IEnumerable<string> entries)
	{
		foreach (var entry in entries)
		{
			try
			{
				_fileService.AppendMessage(node.FileName, Constants.SessionFile.RoleSystem, entry);
			}
			catch (Exception ex)
			{
				_log.Warning(ex, "AttentionService: failed to append SYSTEM entry for node {NodeId}", node.NodeId);
			}
		}
	}

	private void RaiseChanged(string nodeId)
	{
		try
		{
			AttentionChanged?.Invoke(this, new AttentionChangedEventArgs(nodeId));
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "AttentionService: AttentionChanged subscriber failed for node {NodeId}", nodeId);
		}
	}

	private void RaiseCreated(string nodeId, IReadOnlyList<AttentionPostOutcomeModel> outcomes)
	{
		var created = outcomes.Where(o => o.IsCreated).Select(o => o.Item).ToList();
		if (created.Count == 0)
			return;

		try
		{
			ItemsCreated?.Invoke(this, new AttentionItemsCreatedEventArgs(nodeId, created));
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "AttentionService: ItemsCreated subscriber failed for node {NodeId}", nodeId);
		}
	}

	private static string Cut(string text, int maxLength) => text.Length > maxLength ? text[..maxLength] : text;

	private static AttentionItemModel Copy(AttentionItemModel item) => new()
	{
		Id                    = item.Id,
		Number                = item.Number,
		Kind                  = item.Kind,
		Title                 = item.Title,
		Body                  = item.Body,
		Options               = item.Options.ToList(),
		Recommendation        = item.Recommendation,
		Key                   = item.Key,
		Status                = item.Status,
		Source                = item.Source,
		Answer                = item.Answer,
		ResolutionNote        = item.ResolutionNote,
		IsUserCloseUnreported = item.IsUserCloseUnreported,
		CreatedUtc            = item.CreatedUtc,
		UpdatedUtc            = item.UpdatedUtc,
		ClosedUtc             = item.ClosedUtc,
		Refs                  = item.Refs.Select(CopyRef).ToList(),
		ElevatedRunId         = item.ElevatedRunId,
		IsRunInProgress       = item.IsRunInProgress,
		QueuedAhead           = item.QueuedAhead,
		Questions             = item.Questions.Select(CopyQuestion).ToList(),
	};

	private static AttentionQuestionModel CopyQuestion(AttentionQuestionModel q) => new()
	{
		Number = q.Number, Type = q.Type, Text = q.Text, Choices = q.Choices.ToList(), Recommended = q.Recommended,
		RecommendedChoices = q.RecommendedChoices.ToList(),
	};

	private static AttentionRefModel CopyRef(AttentionRefModel r) => new()
	{
		Kind = r.Kind, Label = r.Label, NodeId = r.NodeId, FileId = r.FileId, EntryId = r.EntryId, Offset = r.Offset, Length = r.Length,
		RefId = r.RefId, Name = r.Name, RelativePath = r.RelativePath, AbsolutePath = r.AbsolutePath, Size = r.Size, Mime = r.Mime,
		MtimeUtc = r.MtimeUtc, Url = r.Url,
	};
}
