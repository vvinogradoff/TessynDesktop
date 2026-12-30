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
		public const string AuthPrefix = "/api/auth";
		public const string Register = "/api/auth/register";
		public const string Forgot = "/api/auth/forgot";
		public const string SetPassword = "/api/auth/set-password";
		public const string Site = "/api/site";
		public const string Account = "/api/account";
		public const string AccountLinkToken = "/api/account/link-token";
		public const string AccountDelete = "/api/account/delete";
		public const string AdminPrefix = "/api/admin";
		public const string AdminAccounts = "/api/admin/accounts";
		public const string AdminApprove = "/api/admin/accounts/{id}/approve";
		public const string AdminReject = "/api/admin/accounts/{id}/reject";
		public const string AdminSuspend = "/api/admin/accounts/{id}/suspend";
		public const string AdminDelete = "/api/admin/accounts/{id}/delete";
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
		public const string TooManyAttemptsMessage = "Too many attempts. Try again later.";
		public const string InvalidEmailMessage = "Enter a valid email address.";
		public const string InvalidNameMessage = "Enter your name (up to 80 characters).";
		public const string RegistrationClosedMessage = "Registration is closed at the moment.";
		public const string BusyMessage = "This isn't possible right now. Try again later.";
		public const string WeakPasswordMessage = "Use at least 12 characters, and not your email address.";
		public const string LinkExpiredMessage = "This link is no longer valid. Ask for a new one.";
		public const string AdminAccountMessage = "The administrator's account can't be deleted.";
		public const string OwnAccountMessage = "You can't do this to this account.";
		public const string InvalidStateMessage = "This account has changed in the meantime. Reload the list.";
		public const string NotFoundMessage = "There is no such account.";
		public const string SentStatus = "sent";
		public const string ApprovedStatus = "approved";
		public const string PendingStatus = "pending";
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
		public const int MinPasswordLength = 12;
		public const int MaxNameLength = 80;
		public const double ConfirmLinkHours = 24;

		/// <summary>As long as the window of <see cref="Defaults.MailsPerAddressPerDay"/>: a stranger who uses up an address's mails then always leaves its owner a link that works.</summary>
		public const double ResetLinkHours = Limits.MailBudgetHours;
		public const double PurgeHours = 1;
		public const int JobQueueCapacity = 200;
		public const string AdministratorName = "Administrator";
		public const string UnreadableFileFormat = "The accounts file {0} cannot be read ({1}). Repair it or restore its .bak file; the server does not start without it, because it would shut every account out.";
		public const string MissingFileFormat = "The accounts file {0} is missing, but its .bak file is there. Restore it from that; only to start over without any of its accounts, remove the .bak file.";
	}

	/// <summary>Machine-readable part of an error answer (<see cref="Models.ErrorResponse"/>): what the web client decides on.</summary>
	public static class ErrorCodes
	{
		public const string InvalidCredentials = "invalidCredentials";
		public const string NotApproved = "notApproved";
		public const string Suspended = "suspended";
		public const string Throttled = "throttled";
		public const string InvalidEmail = "invalidEmail";
		public const string InvalidName = "invalidName";
		public const string RegistrationClosed = "registrationClosed";
		public const string Busy = "busy";
		public const string WeakPassword = "weakPassword";
		public const string LinkExpired = "linkExpired";
		public const string AdminAccount = "adminAccount";
		public const string OwnAccount = "ownAccount";
		public const string InvalidState = "invalidState";
		public const string NotFound = "notFound";
	}

	public static class Mail
	{
		public const int DefaultPort = 587;
		public const int ImplicitTlsPort = 465;
		public const string DefaultFromName = "Tessyn";

		/// <summary>Sender of mails written to the pickup folder when no From is configured.</summary>
		public const string PickupFrom = "tessyn@localhost";

		public const int QueueCapacity = 1000;
		public static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);

		/// <summary>Waits before the second, third and fourth attempt; after that the mail is dropped.</summary>
		public static readonly IReadOnlyList<TimeSpan> RetryDelays = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30)];

		public const string MessageIdHeader = "Message-ID";
		public const string AutoSubmittedHeader = "Auto-Submitted";
		public const string AutoSubmittedValue = "auto-generated";
		public const string SuppressHeader = "X-Auto-Response-Suppress";
		public const string SuppressValue = "All";
		public const string ImplicitTlsProblem = "port 465 (implicit TLS) is not supported, use 587 (STARTTLS)";
		public const string CannotSendWarning = "Mail is not configured: registration notices and password links cannot be sent";

		public const string QuestionsFormat = "\n\nQuestions: {0}";

		public const string ConfirmSubject = "Confirm your email for Tessyn Web";
		public const string ConfirmBodyFormat = """
			Hello,

			someone (hopefully you) registered this address for Tessyn Web at {0}.

			To confirm the address and choose your password, open this link within 24 hours:

			{0}/#/set-password/{1}

			After that, your account waits for approval. You'll get another email when it's ready.

			If this wasn't you, ignore this email. Nothing happens without the link.

			Tessyn
			""";

		public const string WaitingSubject = "Your Tessyn Web account is waiting for approval";
		public const string WaitingBody = """
			Hello,

			this address is already registered for Tessyn Web, and the account is waiting for approval. You don't need to do anything. You'll get an email when it's ready.

			Tessyn
			""";

		public const string AlreadyRegisteredSubject = "You already have a Tessyn Web account";
		public const string AlreadyRegisteredBodyFormat = """
			Hello,

			someone (hopefully you) tried to register this address for Tessyn Web, but it already has an account.

			Sign in: {0}/#/login
			Forgot your password? {0}/#/forgot

			If this wasn't you, you can ignore this email.

			Tessyn
			""";

		public const string ResetSubject = "Choose a new password for Tessyn Web";
		public const string ResetBodyFormat = """
			Hello,

			someone (hopefully you) asked for a new password for your Tessyn Web account.

			To choose one, open this link within 24 hours:

			{0}/#/set-password/{1}

			This signs you out on all your devices. If this wasn't you, ignore this email. Your password stays as it is.

			Tessyn
			""";

		public const string PasswordChangedSubject = "Your Tessyn Web password was changed";
		public const string PasswordChangedBodyFormat = """
			Hello,

			the password of your Tessyn Web account was just changed, and all your devices were signed out.

			If this wasn't you, choose a new password right away: {0}/#/forgot
			If someone else may have been in your account, make a new desktop link token as well: {0}/#/account

			Tessyn
			""";

		public const string ApprovedSubject = "Your Tessyn Web account is ready";
		public const string ApprovedBodyFormat = """
			Hello,

			your Tessyn Web account was approved.

			Sign in: {0}/#/login

			The first page shows how to connect your desktop: you copy a link token into Tessyn on your PC (Settings, Web access).

			Tessyn
			""";

		public const string AdminSubjectFormat = "New Tessyn Web registration: {0}";
		public const string AdminBodyFormat = """
			A new person registered for Tessyn Web and confirmed their email address.

			Name:  {0}
			Email: {1}
			Registered: {2} UTC

			Approve or reject: {3}/#/admin
			""";
		public const string AdminDateFormat = "yyyy-MM-dd HH:mm";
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
		public const int PerIpFailuresPerDay = 30;
		public const int GlobalFailures = 300;
		public const double GlobalWindowMinutes = 60;
		public const int AddressFailures = 20;
		public const double AddressWindowMinutes = 60;
		public const int MailRequestsPerIp = 5;
		public const double MailRequestWindowMinutes = 60;
		public const int MailRequestsPerIpPerDay = 10;
		public const int SetPasswordPerIp = 20;
		public const double SetPasswordWindowMinutes = 60;
		public const int ConcurrentPasswordChecks = 2;
		public const double PasswordCheckWaitSeconds = 5;
		public const int MailsPerAddressPerDay = 5;
		public const int RegistrationMailsPerDay = 50;
		public const int ResetMailsPerDay = 50;
		public const int MaxUnconfirmedAccounts = 500;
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

		/// <summary>The longest wait a timer accepts is about 49 days. The browser opens a new stream by itself when this ends one.</summary>
		public static readonly TimeSpan MaxStreamLifetime = TimeSpan.FromDays(30);
		public const int MaxBodyBytes = 4 * 1024 * 1024;
		public const int LoginBodyBytes = 4 * 1024;
		public const double MailBudgetHours = 24;
		public const int BusyPasswordRetrySeconds = 5;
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
