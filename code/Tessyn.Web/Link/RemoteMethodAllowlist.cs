namespace Tessyn.Web.Link;

/// <summary>The only JSON-RPC methods browsers may call (contract section 3).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class RemoteMethodAllowlist
{
	private static readonly string[] AllowedMethods =
	[
		Constants.Remote.Methods.ClientHello,
		Constants.Remote.Methods.TreeSnapshot,
		Constants.Remote.Methods.TreeWorkers,
		Constants.Remote.Methods.TreeSearch,
		Constants.Remote.Methods.TreeCreateSession,
		Constants.Remote.Methods.RecentList,
		Constants.Remote.Methods.RecentHide,
		Constants.Remote.Methods.TagsSearch,
		Constants.Remote.Methods.SessionGet,
		Constants.Remote.Methods.SessionEntries,
		Constants.Remote.Methods.SessionEntry,
		Constants.Remote.Methods.SessionSend,
		Constants.Remote.Methods.SessionStop,
		Constants.Remote.Methods.SessionQueueGet,
		Constants.Remote.Methods.SessionQueueRemove,
		Constants.Remote.Methods.SessionQueueSendNow,
		Constants.Remote.Methods.SessionQueueDeliver,
		Constants.Remote.Methods.SessionQueueDiscard,
		Constants.Remote.Methods.SessionCompact,
		Constants.Remote.Methods.SessionSetFavorite,
		Constants.Remote.Methods.SessionSetStreaming,
		Constants.Remote.Methods.AttentionList,
		Constants.Remote.Methods.AttentionReply,
		Constants.Remote.Methods.AttentionDismiss,
		// Only the reply draft of an open Focus item: the daemon refuses a call without itemId (FR.23.19).
		Constants.Remote.Methods.DraftGet,
		Constants.Remote.Methods.CatalogGet,
		Constants.Remote.Methods.UsageGet,
		Constants.Remote.Methods.FileRead,
		Constants.Remote.Methods.FilePreview,
		Constants.Remote.Methods.AttachmentList,
		Constants.Remote.Methods.SessionSwitchProfile,
	];

	private static readonly string[] LongMethods =
	[
		Constants.Remote.Methods.SessionEntries,
		Constants.Remote.Methods.TreeSnapshot,
		Constants.Remote.Methods.TagsSearch,
		Constants.Remote.Methods.TreeSearch,
		Constants.Remote.Methods.FileRead,
		Constants.Remote.Methods.FilePreview,
		Constants.Remote.Methods.SessionSwitchProfile,
	];

	/// <summary>Methods that change something on the desktop: delivered in two phases (accepted, then forwarded with retries) and never run twice.</summary>
	private static readonly string[] MutatingMethods =
	[
		Constants.Remote.Methods.TreeCreateSession,
		Constants.Remote.Methods.RecentHide,
		Constants.Remote.Methods.SessionSend,
		Constants.Remote.Methods.SessionStop,
		Constants.Remote.Methods.SessionQueueRemove,
		Constants.Remote.Methods.SessionQueueSendNow,
		Constants.Remote.Methods.SessionQueueDeliver,
		Constants.Remote.Methods.SessionQueueDiscard,
		Constants.Remote.Methods.SessionCompact,
		Constants.Remote.Methods.SessionSetFavorite,
		Constants.Remote.Methods.SessionSetStreaming,
		Constants.Remote.Methods.SessionSwitchProfile,
		Constants.Remote.Methods.AttentionReply,
		Constants.Remote.Methods.AttentionDismiss,
	];

	private readonly HashSet<string> _allowed = new(AllowedMethods, StringComparer.Ordinal);
	private readonly HashSet<string> _long = new(LongMethods, StringComparer.Ordinal);
	private readonly HashSet<string> _mutating = new(MutatingMethods, StringComparer.Ordinal);

	public IReadOnlyCollection<string> Methods => AllowedMethods;

	public bool IsAllowed(string method)
	{
		return _allowed.Contains(method);
	}

	public IReadOnlyCollection<string> MutatingMethodNames => MutatingMethods;

	public bool IsMutating(string method)
	{
		return _mutating.Contains(method);
	}

	/// <summary>Content-heavy methods get the longer server timeout.</summary>
	public bool IsLong(string method)
	{
		return _long.Contains(method);
	}
}
