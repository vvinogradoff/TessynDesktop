using System.Net;
using Microsoft.Extensions.Options;
using Tessyn.Web.Options;

namespace Tessyn.Web.Auth;

/// <summary>Sliding-window counters of password attempts per client IP (IPv6 by /64), per address and overall.</summary>
/// <remarks>
/// An attempt is recorded BEFORE the password is verified (so parallel guesses all count) and removed again on success.
/// An address is counted whether or not it has an account, so the limit tells nothing about who is registered.
/// Created by Claude
/// </remarks>
public sealed class LoginThrottle
{
	private static readonly TimeSpan Day = TimeSpan.FromDays(1);

	private readonly IOptions<TessynWebOptions> _options;
	private readonly TimeProvider _time;
	private readonly object _lock = new();
	private readonly Dictionary<string, List<Attempt>> _perIp = new();
	private readonly Dictionary<string, List<Attempt>> _perAddress = new();
	private readonly List<Attempt> _global = new();
	private DateTimeOffset _lastSweep;

	public LoginThrottle(IOptions<TessynWebOptions> options, TimeProvider time)
	{
		_options = options;
		_time = time;
		_lastSweep = time.GetUtcNow();
	}

	/// <summary>One recorded login attempt.</summary>
	public sealed class Attempt
	{
		internal Attempt(string ipKey, string? addressKey, DateTimeOffset at)
		{
			IpKey = ipKey;
			AddressKey = addressKey;
			At = at;
		}

		internal string IpKey { get; }
		internal string? AddressKey { get; }
		internal DateTimeOffset At { get; }
	}

	/// <summary>Outcome of <see cref="Begin"/>: either blocked (RetryAfter set) or allowed with a recorded attempt.</summary>
	public sealed record Decision(TimeSpan? RetryAfter, Attempt? Attempt);

	/// <summary>The key an address is throttled under: IPv4 as is, IPv6 reduced to its /64.</summary>
	public static string KeyFor(string ip)
	{
		if (!IPAddress.TryParse(ip, out var address))
			return ip;

		if (address.IsIPv4MappedToIPv6)
			return address.MapToIPv4().ToString();

		if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
			return address.ToString();

		var bytes = address.GetAddressBytes();
		Array.Clear(bytes, Constants.Limits.IpV6PrefixBytes, bytes.Length - Constants.Limits.IpV6PrefixBytes);
		return new IPAddress(bytes) + "/64";
	}

	/// <summary>
	/// Checks the limits and, when allowed, records an attempt atomically.
	/// A trusted device is exempt from the address, overall and daily limits (the short per-IP limit still applies).
	/// </summary>
	public Decision Begin(string ip, string? addressKey, bool trustedDevice)
	{
		var throttle = _options.Value.Auth.Throttle;
		var ipKey = KeyFor(ip);
		lock (_lock)
		{
			var now = _time.GetUtcNow();
			Sweep(now, throttle);

			var fromIp = _perIp.GetValueOrDefault(ipKey);
			var wait = WaitFor(fromIp, now, throttle.PerIpFailures, TimeSpan.FromMinutes(throttle.PerIpWindowMinutes));
			if (!trustedDevice)
			{
				// Without this, one computer could use up an address's limit hour after hour and so keep its owner out.
				wait = Longer(wait, WaitFor(fromIp, now, throttle.PerIpFailuresPerDay, Day));
				if (addressKey is not null)
					wait = Longer(wait, WaitFor(_perAddress.GetValueOrDefault(addressKey), now, throttle.AddressFailures, TimeSpan.FromMinutes(throttle.AddressWindowMinutes)));

				wait = Longer(wait, WaitFor(_global, now, throttle.GlobalFailures, TimeSpan.FromMinutes(throttle.GlobalWindowMinutes)));
			}

			if (wait is not null)
				return new Decision(wait, null);

			var attempt = new Attempt(ipKey, addressKey, now);
			Add(_perIp, ipKey, attempt);
			if (addressKey is not null)
				Add(_perAddress, addressKey, attempt);

			_global.Add(attempt);
			return new Decision(null, attempt);
		}
	}

	/// <summary>Successful login: forget this attempt and this IP's earlier failures for the same address, and nothing else.</summary>
	public void Succeed(Attempt attempt)
	{
		lock (_lock)
			Forget(a => a == attempt || (a.IpKey == attempt.IpKey && a.AddressKey == attempt.AddressKey));
	}

	/// <summary>The owner of the address has proved it in another way (a mailed link): this IP's failures for the address no longer count.</summary>
	public void Forgive(string ip, string addressKey)
	{
		var ipKey = KeyFor(ip);
		lock (_lock)
			Forget(a => a.IpKey == ipKey && a.AddressKey == addressKey);
	}

	/// <summary>The password was never looked at (the server was busy): the attempt does not count.</summary>
	public void Cancel(Attempt attempt)
	{
		lock (_lock)
			Forget(a => a == attempt);
	}

	/// <summary>Number of per-IP buckets currently held (diagnostics / tests).</summary>
	public int TrackedIpCount
	{
		get
		{
			lock (_lock)
				return _perIp.Count;
		}
	}

	private void Forget(Predicate<Attempt> which)
	{
		_global.RemoveAll(which);
		Prune(_perIp, which);
		Prune(_perAddress, which);
	}

	private void Sweep(DateTimeOffset now, ThrottleOptions throttle)
	{
		if (now - _lastSweep < TimeSpan.FromMinutes(Constants.Limits.ThrottleSweepMinutes))
			return;

		_lastSweep = now;
		var ipWindow = TimeSpan.FromMinutes(throttle.PerIpWindowMinutes);
		if (ipWindow < Day)
			ipWindow = Day;

		var addressWindow = TimeSpan.FromMinutes(throttle.AddressWindowMinutes);
		var globalWindow = TimeSpan.FromMinutes(throttle.GlobalWindowMinutes);
		Prune(_perIp, a => now - a.At >= ipWindow);
		Prune(_perAddress, a => now - a.At >= addressWindow);
		_global.RemoveAll(a => now - a.At >= globalWindow);
	}

	private static void Add(Dictionary<string, List<Attempt>> buckets, string key, Attempt attempt)
	{
		if (!buckets.TryGetValue(key, out var list))
			buckets[key] = list = [];

		list.Add(attempt);
	}

	private static void Prune(Dictionary<string, List<Attempt>> buckets, Predicate<Attempt> which)
	{
		foreach (var key in buckets.Keys.ToList())
		{
			buckets[key].RemoveAll(which);
			if (buckets[key].Count == 0)
				buckets.Remove(key);
		}
	}

	private static TimeSpan? Longer(TimeSpan? first, TimeSpan? second)
	{
		if (first is null)
			return second;

		return second > first ? second : first;
	}

	/// <summary>How long until there is room again, or null. The attempts are in the order of their time, so the one that is <paramref name="limit"/> back decides.</summary>
	private static TimeSpan? WaitFor(List<Attempt>? attempts, DateTimeOffset now, int limit, TimeSpan window)
	{
		if (attempts is null || attempts.Count < limit)
			return null;

		var wait = attempts[^limit].At + window - now;
		return wait > TimeSpan.Zero ? wait : null;
	}
}
