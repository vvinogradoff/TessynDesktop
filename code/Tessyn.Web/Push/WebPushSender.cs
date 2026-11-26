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
	private readonly WebPushClient _client = new();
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

			await _client.SendNotificationAsync(new PushSubscription(subscription.Endpoint, subscription.P256dh, subscription.Auth), payload, options, cancellationToken);
			return PushSendOutcome.Delivered;
		}
		catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
		{
			return PushSendOutcome.Expired;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "A push could not be delivered");
			return PushSendOutcome.Failed;
		}
	}

	/// <summary>The Topic header (RFC 8030 5.4): at most 32 URL-safe characters, so the tag is hashed.</summary>
	public static string TopicFor(string tag)
	{
		return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(tag)))[..Constants.Push.TopicLength];
	}
}
