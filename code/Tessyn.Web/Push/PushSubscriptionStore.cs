using System.Text.Json;
using Tessyn.Web.Link;
using Tessyn.Web.Models;

namespace Tessyn.Web.Push;

/// <summary>The push subscriptions of the signed-in user's devices, persisted as a JSON file in the state directory.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class PushSubscriptionStore
{
	private readonly PushStateDirectory _state;
	private readonly WireJson _json;
	private readonly TimeProvider _time;
	private readonly ILogger<PushSubscriptionStore> _logger;
	private readonly object _gate = new();
	private readonly List<StoredPushSubscription> _items;

	public PushSubscriptionStore(PushStateDirectory state, WireJson json, TimeProvider time, ILogger<PushSubscriptionStore> logger)
	{
		_state = state;
		_json = json;
		_time = time;
		_logger = logger;
		_items = Load();
	}

	public IReadOnlyList<StoredPushSubscription> GetAll()
	{
		lock (_gate)
			return [.. _items];
	}

	/// <summary>Adds the subscription, or replaces the one with the same endpoint. False when the store is full.</summary>
	public bool Add(string endpoint, string p256dh, string auth)
	{
		lock (_gate)
		{
			var existing = _items.FindIndex(s => s.Endpoint == endpoint);
			if (existing < 0 && _items.Count >= Constants.Push.MaxSubscriptions)
				return false;

			var stored = new StoredPushSubscription(endpoint, p256dh, auth, _time.GetUtcNow());
			if (existing >= 0)
				_items[existing] = stored;
			else
				_items.Add(stored);

			Persist();
			return true;
		}
	}

	public bool Remove(string endpoint)
	{
		lock (_gate)
		{
			var removed = _items.RemoveAll(s => s.Endpoint == endpoint) > 0;
			if (removed)
				Persist();

			return removed;
		}
	}

	private List<StoredPushSubscription> Load()
	{
		var path = _state.FileFor(Constants.Push.SubscriptionsFileName);
		if (path is null || !File.Exists(path))
			return [];

		try
		{
			return JsonSerializer.Deserialize<List<StoredPushSubscription>>(File.ReadAllText(path), _json.Options) ?? [];
		}
		catch (Exception ex) when (ex is JsonException or IOException)
		{
			_logger.LogWarning(ex, "The push subscriptions file could not be read; starting with none");
			return [];
		}
	}

	private void Persist()
	{
		try
		{
			_state.Write(Constants.Push.SubscriptionsFileName, _json.Serialize(_items));
		}
		catch (IOException ex)
		{
			_logger.LogWarning(ex, "The push subscriptions file could not be written");
		}
	}
}
