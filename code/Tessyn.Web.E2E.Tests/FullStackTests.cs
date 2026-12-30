using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.E2E.Tests.Harness;
using TessynDesktop.Models;
using Xunit.Abstractions;

namespace Tessyn.Web.E2E.Tests;

/// <summary>
/// The real thing: Tessyn.Web as a child process on Kestrel (Development, the production SPA from wwwroot),
/// the real RelayConnectorService dialling it over a socket, the seeded Core daemon with the fake claude, and Playwright
/// driving the SPA at 390x844. Enable with <c>TESSYN_FULLSTACK=1</c>.
/// </summary>
/// <remarks>Created by Claude</remarks>
[Trait("Category", "FullStack")]
public sealed class FullStackTests(ITestOutputHelper output)
{
	private const int Port = 5398;
	private const string Password = "fullstack correct horse battery";
	private const string Email = "vitaly@example.test";
	private const string LinkToken = "fullstack-link-token-0123456789-abcdefghij";

	[FullStackFact]
	public async Task Spa_Against_Real_Server_Connector_And_Core()
	{
		using var daemon = await DaemonHarness.CreateAsync();
		daemon.Process.Delay = TimeSpan.FromMilliseconds(300);
		daemon.Process.Reply = prompt => prompt.Contains("compact the conversation", StringComparison.OrdinalIgnoreCase)
			? "[2026-11-12T10:00:00Z] USER\nSummary of the conversation so far.\n\n[2026-11-12T10:00:05Z] ASSISTANT\nNoted."
			: "Fake reply to: " + prompt[..Math.Min(prompt.Length, 40)];

		using var server = await WebServerProcess.StartAsync(Port, _ => new Dictionary<string, string>
		{
			["TessynWeb__Auth__Email"] = Email,
			["TessynWeb__Auth__PasswordHash"] = new PasswordHasher().Hash(Password, 1000),
			["TessynWeb__Link__TokenSha256"] = new SecretTokens().HashOf(LinkToken),
		}, output);

		using var link = new RelayLink(daemon.Dispatcher, daemon.Bus, server.Url, LinkToken, () => new HttpClient { Timeout = Timeout.InfiniteTimeSpan });
		link.Start();
		await link.WaitForStateAsync(RelayState.Connected);

		var exit = await CommandLine.RunBrowserTestAsync("fullstack.spec.ts", new Dictionary<string, string>
		{
			["TESSYN_URL"] = server.Url,
			["TESSYN_EMAIL"] = Email,
			["TESSYN_PASSWORD"] = Password,
		}, output);

		Assert.Equal(0, exit);
	}
}
