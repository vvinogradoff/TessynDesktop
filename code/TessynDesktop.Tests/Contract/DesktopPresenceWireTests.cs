using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Contract;

/// <summary><c>client.setPresence</c> on the wire: loopback only, validated, and counted only while the client's stream is open.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class DesktopPresenceWireTests : IDisposable
{
	private readonly NotificationWireEnv _env = new();

	public void Dispose() => _env.Dispose();

	private static JsonObject Report(string clientId, bool away) => new() { ["clientId"] = clientId, ["away"] = away };

	private static int ErrorCode(JsonNode response) => response["error"]!["code"]!.GetValue<int>();

	private static async Task<bool> BecomesAsync(Func<bool> condition, bool expected)
	{
		var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
		while (DateTime.UtcNow < deadline)
		{
			if (condition() == expected)
				return true;
			await Task.Delay(25);
		}

		return condition() == expected;
	}

	[Fact]
	public async Task SetPresence_AnswersOk_AndAPresentReportCountsOnlyWhileTheStreamIsOpen()
	{
		var response = await _env.Server.CallAsync("client.setPresence", Report("wpf", away: false));

		Assert.True(response["result"]!["ok"]!.GetValue<bool>());
		Assert.True(_env.Presence.IsDesktopAway);

		using (var stream = await _env.Server.OpenStreamAsync("?clientId=wpf"))
			Assert.True(await BecomesAsync(() => _env.Presence.IsDesktopAway, false));

		Assert.True(await BecomesAsync(() => _env.Presence.IsDesktopAway, true));
	}

	[Fact]
	public async Task SetPresence_Validation()
	{
		var noClient = await _env.Server.CallAsync("client.setPresence", new JsonObject { ["away"] = true });
		var noAway = await _env.Server.CallAsync("client.setPresence", new JsonObject { ["clientId"] = "wpf" });
		var notBool = await _env.Server.CallAsync("client.setPresence", new JsonObject { ["clientId"] = "wpf", ["away"] = "yes" });
		var longId = await _env.Server.CallAsync("client.setPresence", Report(new string('x', 65), away: false));

		Assert.All(new[] { noClient, noAway, notBool, longId }, r => Assert.Equal(-32602, ErrorCode(r)));
	}

	[Fact]
	public async Task SetPresence_IsLoopbackOnly_TheRelayAnswersMethodNotFound()
	{
		var body = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "client.setPresence", ["params"] = Report("wpf", away: false) }.ToJsonString();

		var response = await _env.Dispatcher.HandleTextAsync(body, TdcpTransport.Relay, CancellationToken.None);
		using var stream = await _env.Server.OpenStreamAsync("?clientId=wpf");

		Assert.Equal(-32601, ErrorCode(response!));
		Assert.True(_env.Presence.IsDesktopAway);
	}
}
