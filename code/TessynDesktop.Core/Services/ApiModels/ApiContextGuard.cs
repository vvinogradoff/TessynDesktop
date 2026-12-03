using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Serilog;

namespace TessynDesktop.Services.ApiModels;

/// <summary>
/// The two gateway guards of a session's API-model requests:
/// <list type="bullet">
/// <item>FR.34.34: after a provider 400 that is about the length (or unclear, on a large request), one retry per turn with the oldest whole
/// exchanges left out (<see cref="ApiConversationShrinker"/>); later requests of the same turn are shortened before they are sent.</item>
/// <item>FR.34.35: one warning per session and model when the tool definitions take a large share of the window.</item>
/// </list>
/// Requests without a session (the Test button) are never touched. Logs carry the model id, the request id and estimates, never a body or key.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiContextGuard
{
	private static readonly ILogger _log = Log.ForContext<ApiContextGuard>();
	private static readonly JsonSerializerOptions _jsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

	private const string MessagesProperty = "messages";
	private const string ToolsProperty = "tools";
	private const string CacheControlProperty = "cache_control";

	private sealed class TurnState
	{
		public bool RetryUsed;
		public double? StickyTarget;
	}

	/// <summary>The turns of one session and model, oldest first; capped at <see cref="Constants.ApiModels.GuardTurnsPerSession"/>.</summary>
	private sealed class SessionTurns
	{
		public readonly Dictionary<string, TurnState> ByKey = new(StringComparer.Ordinal);
		public readonly Queue<string> Order = new();
	}

	private readonly IApiModelSessionNotices? _notices;
	private readonly ConcurrentDictionary<string, SessionTurns> _sessions = new(StringComparer.Ordinal);
	private readonly ConcurrentDictionary<string, byte> _toolWarned = new(StringComparer.Ordinal);

	public ApiContextGuard(IApiModelSessionNotices? notices)
	{
		_notices = notices;
	}

	/// <summary>Parses a session's request, runs the tool-load check (FR.34.35) and shortens it when its turn was shortened before (FR.34.34).</summary>
	public ApiContextPlan Prepare(ApiGatewayCall call, string requestId)
	{
		if (call.Operation != ApiGatewayOperation.Messages || string.IsNullOrEmpty(call.NodeId))
			return ApiContextPlan.PassThrough(call.Body);

		JsonObject? request;
		try
		{
			request = JsonNode.Parse(call.Body) as JsonObject;
		}
		catch (JsonException)
		{
			request = null;
		}

		if (request == null)
			return ApiContextPlan.PassThrough(call.Body);

		CheckToolLoad(call, request, requestId);

		var estimate = ApiRequestSizeEstimator.RequestTokens(request);
		var turnKey = TurnKeyOf(request);
		if (turnKey == null)
			return new ApiContextPlan(call.Body, request, null, estimate, false);

		var turns = _sessions.GetOrAdd(SessionKey(call), _ => new SessionTurns());
		double? sticky;
		bool retryUsed;
		lock (turns)
		{
			turns.ByKey.TryGetValue(turnKey, out var state);
			sticky = state?.StickyTarget;
			retryUsed = state?.RetryUsed == true;
		}

		if (sticky is { } target && estimate > target)
		{
			var shortened = ApiConversationShrinker.Shrink(request, target);
			if (shortened != null)
			{
				_log.Information("ApiGateway: model {Model} turn shortened before sending: ~{Estimate} -> ~{Shortened} tokens, {Dropped} message(s) left out ({Request})",
					call.Model.Id, (int)estimate, shortened.EstimatedTokens, shortened.DroppedMessages, requestId);
				return new ApiContextPlan(Serialize(shortened.Body), request, turnKey, estimate, false);
			}

			_log.Warning("ApiGateway: model {Model} turn could not be shortened further (~{Estimate} tokens) ({Request})", call.Model.Id, (int)estimate, requestId);
		}

		return new ApiContextPlan(call.Body, request, turnKey, estimate, !retryUsed);
	}

	/// <summary>
	/// Decides the one retry after a provider 400 (FR.34.34): the shortened request, or null when the 400 is not retried. A non-null result
	/// uses the turn's retry.
	/// </summary>
	/// <param name="errorMessage">The provider's error message, extracted from the body (never logged).</param>
	public ApiContextRetry? PlanRetry(ApiGatewayCall call, ApiContextPlan plan, string? errorMessage, string requestId)
	{
		if (!plan.CanRetry || plan.Request == null || plan.TurnKey == null || string.IsNullOrEmpty(call.NodeId))
			return null;

		var rejection = ApiProviderRejectionClassifier.Classify(errorMessage);
		var window = (double)(rejection.StatedLimitTokens ?? call.Model.ContextWindow ?? Constants.ApiModels.FallbackContextWindow);
		var estimate = plan.EstimatedTokens;

		if (rejection.Kind == ApiProviderRejectionKind.Malformed)
		{
			_log.Information("ApiGateway: model {Model} provider 400 classified {Kind}, not retried (~{Estimate} tokens) ({Request})",
				call.Model.Id, rejection.Kind, (int)estimate, requestId);
			return null;
		}

		if (rejection.Kind == ApiProviderRejectionKind.Unclear
			&& estimate < Math.Min(Constants.ApiModels.UnclearRetryMinTokens, window * Constants.ApiModels.UnclearRetryWindowRatio))
		{
			_log.Information("ApiGateway: model {Model} provider 400 classified {Kind} on a small request, not retried (~{Estimate} tokens, window {Window}) ({Request})",
				call.Model.Id, rejection.Kind, (int)estimate, (int)window, requestId);
			return null;
		}

		var target = Math.Min(estimate * Constants.ApiModels.ShrinkEstimateRatio, window * Constants.ApiModels.ShrinkWindowRatio);
		var shortened = ApiConversationShrinker.Shrink(plan.Request, target);
		if (shortened == null)
		{
			_log.Warning("ApiGateway: model {Model} provider 400 classified {Kind}, but the request has no earlier exchange to leave out (~{Estimate} tokens); not retried ({Request})",
				call.Model.Id, rejection.Kind, (int)estimate, requestId);
			return null;
		}

		MarkRetryUsed(call, plan.TurnKey);
		_log.Information("ApiGateway: model {Model} provider 400 classified {Kind}; retrying once shortened: ~{Estimate} -> ~{Shortened} tokens (target ~{Target}, window {Window}), {Dropped} message(s) left out ({Request})",
			call.Model.Id, rejection.Kind, (int)estimate, shortened.EstimatedTokens, (int)target, (int)window, shortened.DroppedMessages, requestId);
		return new ApiContextRetry(Serialize(shortened.Body), shortened.DroppedMessages, target, rejection.Kind);
	}

	/// <summary>The retry was answered with a success: later requests of the turn are shortened to the same target; the session gets the notice.</summary>
	public void RetrySucceeded(ApiGatewayCall call, ApiContextPlan plan, ApiContextRetry retry, string requestId)
	{
		if (plan.TurnKey == null || string.IsNullOrEmpty(call.NodeId))
			return;

		var turns = _sessions.GetOrAdd(SessionKey(call), _ => new SessionTurns());
		lock (turns)
			StateOf(turns, plan.TurnKey).StickyTarget = retry.TargetTokens;

		_log.Information("ApiGateway: model {Model} shortened retry succeeded ({Request})", call.Model.Id, requestId);
		_notices?.Post(call.NodeId, string.Format(CultureInfo.InvariantCulture, Constants.ApiModels.ShrinkNoticeFormat, call.Model.DisplayName, retry.DroppedMessages));
	}

	/// <summary>The retry was refused with 400 too: the CLI gets the original error.</summary>
	public void RetryFailed(ApiGatewayCall call, int status, string requestId) =>
		_log.Warning("ApiGateway: model {Model} shortened retry answered {Status}; the original error is passed on ({Request})", call.Model.Id, status, requestId);

	/// <summary>FR.34.35: once per session and model, a WRN and a SYSTEM notice when the tools take a large share of the window.</summary>
	private void CheckToolLoad(ApiGatewayCall call, JsonObject request, string requestId)
	{
		if (request[ToolsProperty] is not JsonArray { Count: > 0 } tools)
			return;

		var key = SessionKey(call);
		if (_toolWarned.ContainsKey(key))
			return;

		var toolTokens = tools.ToJsonString(_jsonOptions).Length / Constants.ApiModels.GuardCharsPerToken;
		var window = call.Model.ContextWindow ?? Constants.ApiModels.FallbackContextWindow;
		if (toolTokens < window * Constants.ApiModels.ToolLoadWarningRatio || !_toolWarned.TryAdd(key, 0))
			return;

		var percent = toolTokens * 100.0 / window;
		_log.Warning("ApiGateway: model {Model} gets {Count} tool definitions of ~{ToolTokens} tokens, {Percent:0}% of its {Window}-token window ({Request})",
			call.Model.Id, tools.Count, (int)toolTokens, percent, window, requestId);
		_notices?.Post(call.NodeId!, string.Format(CultureInfo.InvariantCulture, Constants.ApiModels.ToolLoadNoticeFormat,
			call.Model.DisplayName, (int)toolTokens, percent, window));
	}

	private void MarkRetryUsed(ApiGatewayCall call, string turnKey)
	{
		var turns = _sessions.GetOrAdd(SessionKey(call), _ => new SessionTurns());
		lock (turns)
			StateOf(turns, turnKey).RetryUsed = true;
	}

	private static TurnState StateOf(SessionTurns turns, string turnKey)
	{
		if (turns.ByKey.TryGetValue(turnKey, out var state))
			return state;

		state = new TurnState();
		turns.ByKey[turnKey] = state;
		turns.Order.Enqueue(turnKey);
		while (turns.Order.Count > Constants.ApiModels.GuardTurnsPerSession)
			turns.ByKey.Remove(turns.Order.Dequeue());
		return state;
	}

	private static string SessionKey(ApiGatewayCall call) => call.NodeId + "\n" + call.Model.Id;

	/// <summary>A turn is identified by its last user message without a tool result: its position and a hash of its content.</summary>
	private static string? TurnKeyOf(JsonObject request)
	{
		if (request[MessagesProperty] is not JsonArray messages)
			return null;

		var index = ApiConversationShrinker.LastFreshUserIndex(messages);
		if (index < 0)
			return null;

		var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Fingerprint(messages[index])));
		return index.ToString(CultureInfo.InvariantCulture) + ":" + Convert.ToHexString(hash, 0, 8);
	}

	/// <summary>The content of a message without <c>cache_control</c>: the CLI moves its cache breakpoint to the newest message on every request.</summary>
	private static string Fingerprint(JsonNode? message)
	{
		var content = message?["content"]?.DeepClone();
		if (content is JsonArray blocks)
			foreach (var block in blocks.OfType<JsonObject>())
				block.Remove(CacheControlProperty);
		return content?.ToJsonString() ?? string.Empty;
	}

	private static byte[] Serialize(JsonObject body) => Encoding.UTF8.GetBytes(body.ToJsonString(_jsonOptions));
}
