namespace Tessyn.Web;

/// <remarks>Created by Claude</remarks>
public static partial class Constants
{
	public static class Config
	{
		public const string Section = "TessynWeb";
		public const string ExtraConfigVariable = "TESSYN_WEB_CONFIG";
		public const string ServiceName = "Tessyn.Web";
	}

	public static class Cli
	{
		public const string HashPasswordVerb = "hash-password";
		public const string NewLinkTokenVerb = "new-link-token";
		public const string TokenLabel = "token: ";
		public const string TokenSha256Label = "sha256: ";
		public const string PasswordPrompt = "Enter password (read from stdin): ";
		public const string EmptyPasswordError = "No password supplied on stdin.";
	}

	public static class Paths
	{
		public const string ApiPrefix = "/api";
		public const string LinkPrefix = "/link";
		public const string Health = "/healthz";
		public const string Login = "/api/auth/login";
		public const string Logout = "/api/auth/logout";
		public const string Me = "/api/auth/me";
		public const string Rpc = "/api/rpc";
		public const string Requests = "/api/requests/{requestId}";
		public const string Events = "/api/events";
		public const string Go = "/go";
		public const string Attachments = "/api/attachments";
		public const string LinkStream = "/link/stream";
		public const string LinkReply = "/link/reply";
		public const string LinkEvents = "/link/events";
		public const string LinkBlob = "/link/blob/{blobId}";
		public const string IndexFile = "index.html";
		public const string AssetsPrefix = "/assets/";
	}

	public static class Headers
	{
		public const string Client = "X-Tessyn-Client";
		public const string ClientValue = "web";
		public const string Daemon = "X-Tessyn-Daemon";
		public const string Protocol = "X-Tessyn-Protocol";
		public const string AccelBuffering = "X-Accel-Buffering";
		public const string LastEventId = "Last-Event-ID";
		public const string ContentSecurityPolicy = "Content-Security-Policy";
		public const string ContentTypeOptions = "X-Content-Type-Options";
		public const string ReferrerPolicy = "Referrer-Policy";
		public const string FrameOptions = "X-Frame-Options";
		public const string BearerPrefix = "Bearer ";
	}

	public static class HeaderValues
	{
		public const string ContentSecurityPolicy = "default-src 'self'; img-src 'self' data: blob: https:; media-src 'self' blob: https:; style-src 'self' 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; form-action 'self'; base-uri 'none'; object-src 'none'";
		public const string NoSniff = "nosniff";
		public const string NoReferrer = "no-referrer";
		public const string FrameDeny = "DENY";
		public const string NoStore = "no-store";
		public const string NoCache = "no-cache";
		public const string AccelBufferingOff = "no";
		public const string ImmutableAssets = "public, max-age=31536000, immutable";
		public const string ProtocolVersion = "1";
	}

	public static class ContentTypes
	{
		public const string EventStream = "text/event-stream";
		public const string Json = "application/json";
		public const string Html = "text/html; charset=utf-8";
	}

	public static class Auth
	{
		public const string CookieName = "__Host-Tessyn.Auth";
		public const string DeviceCookieName = "__Host-Tessyn.Device";
		public const string DeviceProtectorPurpose = "Tessyn.Web.TrustedDevice.v1";
		public const string DevicePayloadVersion = "v2";
		public const char DevicePayloadSeparator = '|';
		public const int DeviceCookieDays = 180;
		public const string StampClaim = "tessyn:stamp";
		public const string AbsoluteExpiryClaim = "tessyn:abs-exp";
		public const string CookieScheme = "TessynCookie";
		public const string InvalidCredentialsMessage = "Invalid email or password";
		public const string NotApprovedMessage = "Your account isn't approved yet. You'll get an email when it is.";
		public const string SuspendedMessage = "This account is suspended.";
		public const string ThrottledMessage = "Too many failed attempts";
		public const string RetryAfterHeader = "Retry-After";
		public const string MissingClientHeaderMessage = "Missing X-Tessyn-Client header";
		public const string UnknownClientIp = "unknown";
		public const string PayloadTooLargeMessage = "Request body too large";
	}

	public static class Pbkdf2
	{
		public const string Prefix = "pbkdf2-sha256";
		public const char Separator = '$';
		public const int Iterations = 600_000;
		public const int SaltBytes = 16;
		public const int HashBytes = 32;
		public const int MinIterations = 1;
		public const int MaxIterations = 10_000_000;
		public const int PartCount = 4;

		/// <summary>Checked when there is no account, so that takes as long as a wrong password. All-zero salt and hash: no password matches it.</summary>
		public const string DecoyHash = "pbkdf2-sha256$600000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";
	}

	public static class Accounts
	{
		public const string FileName = "accounts.json";
		public const int FileVersion = 1;
		public const string AdministratorName = "Administrator";
		public const string UnreadableFileFormat = "The accounts file {0} cannot be read ({1}). Repair it or restore its .bak file; the server does not start without it, because it would shut every account out.";
	}

	/// <summary>Machine-readable part of an error answer (<see cref="Models.ErrorResponse"/>): what the web client decides on.</summary>
	public static class ErrorCodes
	{
		public const string InvalidCredentials = "invalidCredentials";
		public const string NotApproved = "notApproved";
		public const string Suspended = "suspended";
		public const string Throttled = "throttled";
	}

	public static class Defaults
	{
		public const int CookieDays = 14;
		public const int AbsoluteDays = 30;
		public const double RequestTimeoutSeconds = 30;
		public const double LongRequestTimeoutSeconds = 60;
		public const double PingSeconds = 15;
		public const double AttachmentFetchTimeoutSeconds = 300;
		public const double BlobTtlMinutes = 60;
		public const string BlobFolderName = "tessyn-web-blobs";
		public const string BlobExtension = ".blob";
		public const int RingBufferEvents = 1000;
		public const double RingBufferMinutes = 10;
		public const int PerIpFailures = 5;
		public const double PerIpWindowMinutes = 15;
		public const int GlobalFailures = 20;
		public const double GlobalWindowMinutes = 60;
	}

	/// <summary>Two-phase delivery of mutating browser calls (accepted at once, delivered to the desktop in the background with retries).</summary>
	public static class Delivery
	{
		public const string RequestIdField = "requestId";
		public const int MaxRequestIdLength = 64;
		public const int DefaultMaxAttempts = 5;
		public const double DefaultOutcomeMinutes = 10;

		/// <summary>Wait before attempt 1, 2, 3, 4 and 5 (seconds).</summary>
		public static readonly double[] DefaultBackoffSeconds = [0, 2, 5, 10, 20];

		public const string StateAccepted = "accepted";
		public const string StateForwarding = "forwarding";
		public const string StateRetrying = "retrying";
		public const string StateDone = "done";
		public const string StateFailed = "failed";

		public const string InvalidRequestIdMessage = "requestId must be 1 to 64 letters, digits, dashes or underscores";
		public const string UnknownRequestMessage = "Unknown request";
		public const string ShuttingDownMessage = "The server is shutting down";
	}

	public static class Limits
	{
		public const int SubscriberQueue = 2000;
		public const int MaxBodyBytes = 4 * 1024 * 1024;
		public const int LoginBodyBytes = 4 * 1024;
		public const int MaxPasswordLength = 1024;
		public const int RpcBodyBytes = 1024 * 1024;
		public const int LinkBodyBytes = 4 * 1024 * 1024;
		public const int IpV6PrefixBytes = 8;
		public const double ThrottleSweepMinutes = 1;
		public const int TokenBytes = 32;
		public const int Sha256HexLength = 64;
		public const int DaemonNameMaxLength = 64;
		public const long MaxUploadBytes = 200L * 1024 * 1024;

		/// <summary>Room for the multipart boundaries and the nodeId field around a file of the maximum size.</summary>
		public const int MultipartOverheadBytes = 1024 * 1024;
		public const int NodeIdMaxLength = 128;

		/// <summary>Most characters of the nodeId field that are read: the id plus some white space around it.</summary>
		public const int NodeIdFieldMaxChars = NodeIdMaxLength + 64;
		public const int BlobIdHexLength = 32;
		public const int CopyBufferBytes = 81920;
		public const int MaxConcurrentUploads = 2;
		public const long MaxBlobDirectoryBytes = 1024L * 1024 * 1024;

		// What one account may make the server hold (FR.37.22). Sizes of JSON text are counted in characters, which is close enough to bytes.
		public const long MaxBlobBytesPerAccount = 400L * 1024 * 1024;
		public const int MaxBrowserStreams = 20;
		public const int MaxCallsInFlight = 64;
		public const int DaemonQueue = 256;
		public const int DaemonQueueChars = 16 * 1024 * 1024;
		public const int UnfinishedParamsChars = 16 * 1024 * 1024;
		public const int LinkBodiesAtOnce = 8;
		public const int RpcBodiesAtOnce = 16;
		public const int MaxEventChars = 1024 * 1024;
		public const int RingBufferChars = 8 * 1024 * 1024;
		public const int SubscriberQueueChars = 8 * 1024 * 1024;
		public const int MaxRememberedRequests = 200;
		public const int RememberedResultChars = 8 * 1024 * 1024;
		public const double HousekeepingMinutes = 1;
		public const int DiskFullWin = 0x70;
		public const int HandleDiskFullWin = 0x27;
		public const int DiskFullUnix = 28;
		public const int HResultCodeMask = 0xFFFF;
	}

	public static class JsonRpc
	{
		public const string Version = "2.0";
		public const int ParseError = -32700;
		public const int InvalidRequest = -32600;
		public const int MethodNotFound = -32601;
		public const int InvalidParams = -32602;
		public const int DaemonOffline = -32001;
		public const int DaemonTimeout = -32002;
		public const int TooManyRequests = -32003;
		public const string ParseErrorMessage = "Parse error";
		public const string InvalidRequestMessage = "Invalid request";
		public const string MethodNotFoundMessage = "Method not found";
		public const string InvalidParamsMessage = "Invalid params";
		public const string DaemonOfflineMessage = "Daemon offline";
		public const string DaemonTimeoutMessage = "Daemon timeout";
		public const string TooManyRequestsMessage = "Too many requests at once";
	}

	public static class Attachments
	{
		public const string NodeIdField = "nodeId";
		public const string FileField = "file";
		public const string FallbackName = "file";
		public const string OctetStream = "application/octet-stream";
		public const string NotMultipartMessage = "Expected a multipart/form-data upload";
		public const string MissingNodeIdMessage = "Send the nodeId field before the file";
		public const string MissingFileMessage = "No file in the upload";
		public const string DaemonOfflineMessage = "The desktop is offline, so the file cannot be stored. Try again when it is connected.";
		public const string DaemonTimeoutMessage = "The desktop did not finish storing the file in time";
		public const string TooLargeMessage = "The file is larger than the 200 MB limit";
		public const string BadUploadMessage = "The upload could not be read";
		public const string DaemonRefusedPrefix = "The desktop refused the file: ";
		public const string BadReplyMessage = "The desktop sent an unexpected reply";
		public const string BusyMessage = "Too many uploads are running right now. Try again in a moment.";
		public const string StorageFullMessage = "The server has no room for the upload right now. Try again later.";
	}

	public static class Notifications
	{
		public const string LinkStatus = "link.status";
		public const string Resync = "resync";

		/// <summary>Server-made progress of one mutating request (see <see cref="Delivery"/>); fanned out to browsers on the event stream.</summary>
		public const string RequestProgress = "request.progress";

		/// <summary>A new Focus item was created in a session (daemon notification); the relay turns it into a Web Push.</summary>
		public const string AttentionPosted = "attention.posted";
	}

	public static class Push
	{
		public const string KeyPath = "/api/push/key";
		public const string SubscribePath = "/api/push/subscribe";
		public const string UnsubscribePath = "/api/push/unsubscribe";

		public const string VapidFileName = "vapid-keys.json";
		public const string SubscriptionsFileName = "push-subscriptions.json";

		public const int SubscriptionBodyBytes = 8 * 1024;
		public const int MaxEndpointLength = 2048;
		public const int MaxKeyLength = 256;
		public const int MaxSubscriptions = 20;

		/// <summary>Longest title or text of a notification; a push payload is limited to about 4 KB anyway.</summary>
		public const int MaxTextLength = 500;

		// Outbound push connection: pushes are hours apart and push services drop idle connections silently, so a pooled
		// connection must not outlive a short idle period; one send never waits long and is retried once on a fresh connection.
		public static readonly TimeSpan ConnectionIdleTimeout = TimeSpan.FromSeconds(30);
		public static readonly TimeSpan ConnectionLifetime = TimeSpan.FromMinutes(5);
		public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
		public static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(20);
		public const int SendAttempts = 2;

		public const int TimeToLiveSeconds = 24 * 60 * 60;
		public const string UrgencyHeader = "Urgency";
		public const string TopicHeader = "Topic";
		public const string UrgencyHigh = "high";
		public const string UrgencyNormal = "normal";
		public const int TopicLength = 32;

		public const string TitleSeparator = " · ";
		public const string BatchTag = "tessyn-focus-batch";
		public const string BatchTitle = "Tessyn Focus";
		public const string BatchBodyFormat = "{0} new Focus items";
		public const string InvalidSubscriptionMessage = "Invalid push subscription";
		public const string TooManySubscriptionsMessage = "Too many push subscriptions";
		public const string AnySubdomainPrefix = "*.";

		/// <summary>The push services of the browsers. The server posts to whatever a subscription names, so only these are accepted.</summary>
		public static readonly IReadOnlyList<string> AllowedHosts = ["fcm.googleapis.com", "*.push.apple.com", "*.push.services.mozilla.com", "*.notify.windows.com"];

		public const string KindCritical = "critical";
		public const string KindAlert = "alert";
		public const string KindAsk = "ask";
		public const string KindTodo = "todo";
		public static readonly IReadOnlyList<string> PushingKinds = [KindCritical, KindAlert, KindAsk, KindTodo];
		public static readonly IReadOnlyList<string> HighUrgencyKinds = [KindCritical, KindAsk];
	}

	public static class Remote
	{
		public static class Methods
		{
			public const string ClientHello = "client.hello";
			public const string TreeSnapshot = "tree.snapshot";
			public const string TreeWorkers = "tree.workers";
			public const string TreeSearch = "tree.search";
			public const string TreeCreateSession = "tree.createSession";
			public const string RecentList = "recent.list";
			public const string RecentHide = "recent.hide";
			public const string TagsSearch = "tags.search";
			public const string SessionGet = "session.get";
			public const string SessionEntries = "session.entries";
			public const string SessionEntry = "session.entry";
			public const string SessionSend = "session.send";
			public const string SessionStop = "session.stop";
			public const string SessionQueueGet = "session.queue.get";
			public const string SessionQueueRemove = "session.queue.remove";
			public const string SessionQueueSendNow = "session.queue.sendNow";
			public const string SessionQueueDeliver = "session.queue.deliver";
			public const string SessionQueueDiscard = "session.queue.discard";
			public const string SessionCompact = "session.compact";
			public const string SessionSetFavorite = "session.setFavorite";
			public const string SessionSetStreaming = "session.setStreaming";
			public const string AttentionList = "attention.list";
			public const string AttentionReply = "attention.reply";
			public const string AttentionDismiss = "attention.dismiss";
			public const string DraftGet = "draft.get";
			public const string CatalogGet = "catalog.get";
			public const string UsageGet = "usage.get";
			public const string FileRead = "file.read";
			public const string FilePreview = "file.preview";
			public const string AttachmentList = "attachment.list";
			public const string AttachmentFetch = "attachment.fetch";
			public const string SessionSwitchProfile = "session.switchProfile";
		}
	}

	public static class SpaFallback
	{
		public const string NotBuiltHtml = "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>Tessyn Web</title></head><body style=\"font-family:sans-serif;margin:2rem\"><h1>Tessyn Web</h1><p>The web client has not been built yet (wwwroot/index.html is missing).</p></body></html>";
	}
}
