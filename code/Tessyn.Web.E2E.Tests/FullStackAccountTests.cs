using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.E2E.Tests.Harness;
using TessynDesktop.Models;
using Xunit.Abstractions;

namespace Tessyn.Web.E2E.Tests;

/// <summary>
/// TC.WA.51: the whole life of an account on the real stack. The browser registers, is approved, makes link tokens, chooses a new password and deletes
/// the account; this side is the person's PC and connects with each token the browser hands over. Enable with <c>TESSYN_FULLSTACK=1</c>.
/// </summary>
/// <remarks>Created by Claude</remarks>
[Trait("Category", "FullStack")]
public sealed class FullStackAccountTests(ITestOutputHelper output)
{
	private const int Port = 5397;
	private const string AdminEmail = "admin@example.test";
	private const string AdminPassword = "the administrator has a long password";
	private const string AdminNotices = "notices@example.test";
	private const string AdminLinkToken = "fullstack-admin-token-0123456789-abcdefghij";

	private static readonly TimeSpan BrowserTimeout = TimeSpan.FromMinutes(3);

	[FullStackFact]
	public async Task New_Account_Registers_Connects_Its_Desktop_And_Is_Deleted()
	{
		using var daemon = await DaemonHarness.CreateAsync();
		daemon.Process.Reply = prompt => "Fake reply to: " + prompt[..Math.Min(prompt.Length, 40)];

		using var server = await WebServerProcess.StartAsync(Port, state => new Dictionary<string, string>
		{
			["TessynWeb__Auth__Email"] = AdminEmail,
			["TessynWeb__Auth__PasswordHash"] = new PasswordHasher().Hash(AdminPassword, 1000),
			["TessynWeb__Link__TokenSha256"] = new SecretTokens().HashOf(AdminLinkToken),
			["TessynWeb__Registration__Enabled"] = "true",
			["TessynWeb__Registration__PublicBaseUrl"] = $"http://127.0.0.1:{Port}",
			["TessynWeb__Registration__AdminEmail"] = AdminNotices,
			["TessynWeb__Smtp__PickupDirectory"] = MailsIn(state),
		}, output);

		var tokens = Path.Combine(server.StateDirectory, "handed-over");
		Directory.CreateDirectory(tokens);
		var browser = CommandLine.RunBrowserTestAsync("accounts.spec.ts", new Dictionary<string, string>
		{
			["TESSYN_URL"] = server.Url,
			["TESSYN_EMAIL"] = AdminEmail,
			["TESSYN_PASSWORD"] = AdminPassword,
			["TESSYN_NOTICES"] = AdminNotices,
			["TESSYN_MAILS"] = MailsIn(server.StateDirectory),
			["TESSYN_TOKENS"] = tokens,
		}, output);

		using (var first = Connect(daemon, server, await TokenAsync(tokens, "first", browser)))
		{
			await first.WaitForStateAsync(RelayState.Connected);

			var next = await TokenAsync(tokens, "second", browser);
			await AssertRefusedAsync(first);
			first.Stop();

			using var second = Connect(daemon, server, next);
			await second.WaitForStateAsync(RelayState.Connected);
			Assert.Equal(0, await browser.WaitAsync(BrowserTimeout));

			// The browser deleted the account at the end.
			await AssertRefusedAsync(second);
		}
	}

	private static string MailsIn(string state) => Path.Combine(state, "mails");

	private static RelayLink Connect(DaemonHarness daemon, WebServerProcess server, string token)
	{
		var link = new RelayLink(daemon.Dispatcher, daemon.Bus, server.Url, token, () => new HttpClient { Timeout = Timeout.InfiniteTimeSpan });
		link.Start();
		return link;
	}

	/// <summary>Not merely disconnected: the server no longer accepts the token.</summary>
	private static async Task AssertRefusedAsync(RelayLink link)
	{
		var until = DateTime.UtcNow + TimeSpan.FromSeconds(15);
		while (link.Connector.Status.LastError != TessynDesktop.Constants.Remote.Link.TokenRejectedMessage)
		{
			Assert.True(DateTime.UtcNow < until, $"The old link token still works: {link.Connector.Status.State}, {link.Connector.Status.LastError}");
			await Task.Delay(25);
		}
	}

	private static async Task<string> TokenAsync(string directory, string name, Task<int> browser)
	{
		var file = Path.Combine(directory, name);
		while (!File.Exists(file))
		{
			Assert.False(browser.IsCompleted, "The browser test ended before it handed over a link token; its output says why");
			await Task.Delay(50);
		}

		return await File.ReadAllTextAsync(file);
	}
}
