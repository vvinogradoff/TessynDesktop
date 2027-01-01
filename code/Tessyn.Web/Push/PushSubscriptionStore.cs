using System.Text.Json;
using Tessyn.Web.Accounts;
using Tessyn.Web.Hosting;
using Tessyn.Web.Link;
using Tessyn.Web.Models;

namespace Tessyn.Web.Push;

/// <summary>The push subscriptions of every account's devices, persisted as a JSON file in the state directory. One browser (endpoint) belongs to one account: the last that subscribed with it.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class PushSubscriptionStore
{
	private readonly StateDirectory _state;
	private readonly WireJson _json;
	private readonly TimeProvider _time;
	private readonly ILogger<PushSubscriptionStore> _logger;
	private readonly object _gate = new();
	private readonly List<StoredPushSubscription> _items;

	public PushSubscriptionStore(StateDirectory state, AccountStore accounts, WireJson json, TimeProvider time, ILogger<PushSubscriptionStore> logger)
	{
		_state = state;
		_json = json;
		_time = time;
		_logger = logger;
		_items = Load(accounts);
	}

	public IReadOnlyList<StoredPushSubscription> GetAll(string accountId)
	{
		lock (_gate)
			return [.. _items.Where(s => s.AccountId == accountId)];
	}

	/// <summary>Adds the subscription, or replaces the one with the same endpoint (also when it was another account's). False when the account has too many.</summary>
	public bool Add(string accountId, string endpoint, string p256dh, string auth)
	{
		lock (_gate)
		{
			var existing = _items.FindIndex(s => s.Endpoint == endpoint);
			var isOwn = existing >= 0 && _items[existing].AccountId == accountId;
			if (!isOwn && _items.Count(s => s.AccountId == accountId) >= Constants.Push.MaxSubscriptions)
				return false;

			var stored = new StoredPushSubscription(endpoint, p256dh, auth, _time.GetUtcNow(), accountId);
			if (existing >= 0)
				_items[existing] = stored;
			else
				_items.Add(stored);

			Persist();
			return true;
		}
	}

	/// <summary>False when the account has no such subscription; another account's is left alone.</summary>
	public bool Remove(string accountId, string endpoint)
	{
		return RemoveWhere(s => s.AccountId == accountId && s.Endpoint == endpoint);
	}

	public void RemoveAccount(string accountId)
	{
		RemoveWhere(s => s.AccountId == accountId);
	}

	private bool RemoveWhere(Predicate<StoredPushSubscription> match)
	{
		lock (_gate)
		{
			var removed = _items.RemoveAll(match) > 0;
			if (removed)
				Persist();

			return removed;
		}
	}

	private List<StoredPushSubscription> Load(AccountStore accounts)
	{
		var path = _state.FileFor(Constants.Push.SubscriptionsFileName);
		if (path is null || !File.Exists(path))
			return [];

		try
		{
			var stored = JsonSerializer.Deserialize<List<StoredPushSubscription>>(File.ReadAllText(path), _json.Options) ?? [];
			// Entries from before there were accounts are the administrator's: that was the only login.
			var administrator = accounts.GetAll().FirstOrDefault(a => a.IsAdmin)?.Id;
			return [.. stored.Select(s => s.AccountId is null ? s with { AccountId = administrator } : s).Where(s => accounts.Find(s.AccountId) is not null)];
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
