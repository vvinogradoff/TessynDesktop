using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Tessyn.Web.Link;
using Tessyn.Web.Models;
using Tessyn.Web.Options;
using WebPush;

namespace Tessyn.Web.Push;

/// <summary>Delivers over RFC 8030 / 8291 / 8292 with the WebPush package: encrypted payload, VAPID-signed, TTL one day.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class WebPushSender : IPushSender
{
	private readonly WebPushClient _client = new(new HttpClient(new SocketsHttpHandler
	{
		// A redirect would send the post somewhere the address was not checked for.
		AllowAutoRedirect           = false,
		PooledConnectionIdleTimeout = Constants.Push.ConnectionIdleTimeout,
		PooledConnectionLifetime    = Constants.Push.ConnectionLifetime,
		ConnectTimeout              = Constants.Push.ConnectTimeout,
	}) { Timeout = Constants.Push.SendTimeout });
	private readonly VapidDetails _vapid;
	private readonly WireJson _json;
	private readonly ILogger<WebPushSender> _logger;

	public WebPushSender(VapidKeyStore keys, IOptions<TessynWebOptions> options, WireJson json, ILogger<WebPushSender> logger)
	{
		_vapid = new VapidDetails(options.Value.Push.Subject, keys.Keys.PublicKey, keys.Keys.PrivateKey);
		_json = json;
		_logger = logger;
	}

	public async Task<PushSendOutcome> SendAsync(StoredPushSubscription subscription, PushMessage message, CancellationToken cancellationToken)
	{
		try
		{
			var payload = _json.Serialize(new PushPayload(message.Title, message.Body, message.Tag, new PushPayloadData(message.NodeId, message.ItemId)));
			var options = new Dictionary<string, object>
			{
				["vapidDetails"] = _vapid,
				["TTL"] = Constants.Push.TimeToLiveSeconds,
				["headers"] = new Dictionary<string, object>
				{
					[Constants.Push.UrgencyHeader] = message.IsUrgent ? Constants.Push.UrgencyHigh : Constants.Push.UrgencyNormal,
					[Constants.Push.TopicHeader] = TopicFor(message.Tag),
				},
			};

			var target = new PushSubscription(subscription.Endpoint, subscription.P256dh, subscription.Auth);
			for (var attempt = 1; ; attempt++)
			{
				try
				{
					await _client.SendNotificationAsync(target, payload, options, cancellationToken);
					break;
				}
				catch (Exception ex) when (attempt < Constants.Push.SendAttempts && !cancellationToken.IsCancellationRequested
					&& ex is TaskCanceledException or HttpRequestException)
				{
					_logger.LogInformation("Push attempt {Attempt} failed ({Error}); retrying on a fresh connection", attempt, ex.GetType().Name);
				}
			}

			_logger.LogInformation("Push delivered to the push service");
			return PushSendOutcome.Delivered;
		}
		catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
		{
			return PushSendOutcome.Expired;
		}
		catch (Exception ex)
		{
			// Not the exception itself: its text can hold the subscription address, which is a secret.
			_logger.LogWarning("A push could not be delivered ({Error}, {Status})", ex.GetType().Name, (ex as WebPushException)?.StatusCode);
			return PushSendOutcome.Failed;
		}
	}

	/// <summary>The Topic header (RFC 8030 5.4): at most 32 URL-safe characters, so the tag is hashed.</summary>
	public static string TopicFor(string tag)
	{
		return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(tag)))[..Constants.Push.TopicLength];
	}
}
