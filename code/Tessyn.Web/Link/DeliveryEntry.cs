using System.Text.Json;
using Tessyn.Web.Models;

namespace Tessyn.Web.Link;

/// <summary>Server-side record of one mutating browser request while it is delivered to the desktop, and for a while after.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class DeliveryEntry
{
	private readonly object _gate = new();
	private string _state = Constants.Delivery.StateAccepted;
	private int _attempt;
	private JsonElement? _result;
	private JsonRpcErrorBody? _error;
	private DateTimeOffset? _finishedAt;
	private int _paramsChars;
	private int _outcomeChars;

	public DeliveryEntry(string requestId, string method, JsonElement? requestParams, int maxAttempts)
	{
		RequestId = requestId;
		Method = method;
		Params = requestParams;
		_paramsChars = requestParams?.GetRawText().Length ?? 0;
		MaxAttempts = maxAttempts;
	}

	public string RequestId { get; }
	public string Method { get; }
	/// <summary>Released once the entry is finished: only the outcome is remembered.</summary>
	public JsonElement? Params { get; private set; }
	public int MaxAttempts { get; }

	public DateTimeOffset? FinishedAt
	{
		get
		{
			lock (_gate)
				return _finishedAt;
		}
	}

	/// <summary>Size of the params held; 0 once the entry is finished.</summary>
	public int ParamsChars
	{
		get
		{
			lock (_gate)
				return _paramsChars;
		}
	}

	/// <summary>Size of the remembered outcome.</summary>
	public int OutcomeChars
	{
		get
		{
			lock (_gate)
				return _outcomeChars;
		}
	}

	public RequestProgress Snapshot()
	{
		lock (_gate)
			return new RequestProgress(RequestId, _state, _attempt, MaxAttempts, _result, _error);
	}

	/// <summary>Moves to a new state and returns its snapshot; a finished entry never changes again (returns null).</summary>
	public RequestProgress? Advance(string state, int attempt, JsonElement? result, JsonRpcErrorBody? error, DateTimeOffset now)
	{
		lock (_gate)
		{
			if (_finishedAt is not null)
				return null;

			_state = state;
			_attempt = attempt;
			_result = result;
			_error = error;
			if (state is Constants.Delivery.StateDone or Constants.Delivery.StateFailed)
			{
				_finishedAt = now;
				Params = null;
				_paramsChars = 0;
				_outcomeChars = (result?.GetRawText().Length ?? 0) + (error?.Message.Length ?? 0);
			}

			return new RequestProgress(RequestId, _state, _attempt, MaxAttempts, _result, _error);
		}
	}
}
