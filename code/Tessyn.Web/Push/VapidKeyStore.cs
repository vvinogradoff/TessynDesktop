using System.Text.Json;
using Tessyn.Web.Hosting;
using Tessyn.Web.Link;
using Tessyn.Web.Models;
using WebPush;

namespace Tessyn.Web.Push;

/// <summary>The VAPID key pair: generated on the first start and kept in the state directory, so no configuration is needed.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class VapidKeyStore
{
	public VapidKeyStore(StateDirectory state, WireJson json, ILogger<VapidKeyStore> logger)
	{
		var path = state.FileFor(Constants.Push.VapidFileName);
		var loaded = path is not null && File.Exists(path) ? TryLoad(path, json, logger) : null;
		if (loaded is null)
		{
			var generated = VapidHelper.GenerateVapidKeys();
			loaded = new VapidKeyPair(generated.PublicKey, generated.PrivateKey);
			state.Write(Constants.Push.VapidFileName, json.Serialize(loaded));
			logger.LogInformation("Generated a new VAPID key pair");
		}

		Keys = loaded;
	}

	public VapidKeyPair Keys { get; }

	private static VapidKeyPair? TryLoad(string path, WireJson json, ILogger logger)
	{
		try
		{
			var keys = JsonSerializer.Deserialize<VapidKeyPair>(File.ReadAllText(path), json.Options);
			return keys is { PublicKey.Length: > 0, PrivateKey.Length: > 0 } ? keys : null;
		}
		catch (Exception ex) when (ex is JsonException or IOException)
		{
			logger.LogWarning(ex, "The VAPID key file could not be read; a new pair is generated");
			return null;
		}
	}
}
