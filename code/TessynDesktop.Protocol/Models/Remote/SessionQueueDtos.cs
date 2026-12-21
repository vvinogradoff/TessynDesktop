using System;
using System.Collections.Generic;

namespace TessynDesktop.Models.Remote;

/// <summary>One row of the queue strip (FR.12.40). <paramref name="State"/> is <c>queued</c> or <c>held</c>.</summary>
/// <param name="Id">The item id the other queue methods take.</param>
/// <param name="Source">The FR.12.38 source label: <c>you</c>, <c>web</c>, <c>Focus answers A13, A14</c>, <c>Telegram</c>, <c>'name'</c>, <c>schedule</c>, <c>worker results</c>.</param>
/// <remarks>Created by Claude</remarks>
public sealed record SessionQueueItemDto(
	string Id,
	string State,
	string Source,
	string FirstLine,
	DateTimeOffset QueuedAtUtc,
	IReadOnlyList<string>? FocusItemIds = null);

/// <summary>Answer of <c>session.queue.get</c>: the queued rows in run order, then the held ones.</summary>
/// <param name="SendNow"><c>inject</c> or <c>interrupt</c>: what Send now of a queued row would do (its button text).</param>
/// <remarks>Created by Claude</remarks>
public sealed record SessionQueueResult(
	string NodeId,
	bool OnHold,
	string SendNow,
	IReadOnlyList<SessionQueueItemDto> Items);

/// <summary>Answer of <c>session.queue.remove</c>.</summary>
public sealed record SessionQueueRemoveResult(bool Removed);

/// <summary>Answer of <c>session.queue.sendNow</c>: <c>injected</c>, <c>interrupted</c> or <c>notFound</c>.</summary>
public sealed record SessionQueueSendNowResult(string Outcome);

/// <summary>Answer of <c>session.queue.deliver</c>.</summary>
public sealed record SessionQueueDeliverResult(bool Released);

/// <summary>Answer of <c>session.queue.discard</c>.</summary>
public sealed record SessionQueueDiscardResult(bool Discarded);

/// <summary>Payload of the <c>session.queue.changed</c> event.</summary>
public sealed record SessionQueueChangedPayload(string NodeId);
