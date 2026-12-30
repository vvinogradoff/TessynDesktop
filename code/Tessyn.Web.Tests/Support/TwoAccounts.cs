using System.Text;
using System.Text.Json;

namespace Tessyn.Web.Tests.Support;

/// <summary>One server with two approved accounts, each signed in on a browser.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TwoAccounts : IAsyncDisposable
{
	private TwoAccounts(TessynWebFactory factory, TestAccount alice, TestAccount bob, HttpClient aliceBrowser, HttpClient bobBrowser)
	{
		Factory = factory;
		Alice = alice;
		Bob = bob;
		AliceBrowser = aliceBrowser;
		BobBrowser = bobBrowser;
	}

	public TessynWebFactory Factory { get; }
	public TestAccount Alice { get; }
	public TestAccount Bob { get; }
	public HttpClient AliceBrowser { get; }
	public HttpClient BobBrowser { get; }

	public static async Task<TwoAccounts> StartAsync(TessynWebFactory? factory = null)
	{
		factory ??= new TessynWebFactory { PushSender = new FakePushSender() };
		var alice = factory.AddAccount("alice@example.test");
		var bob = factory.AddAccount("bob@example.test");
		return new TwoAccounts(factory, alice, bob, await factory.CreateLoggedInBrowserAsync(alice), await factory.CreateLoggedInBrowserAsync(bob));
	}

	public static Task<HttpResponseMessage> PostRpcAsync(HttpClient browser, string method, string? requestId = null)
	{
		var request = requestId is null ? string.Empty : $",\"requestId\":\"{requestId}\"";
		var content = new StringContent($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\"{request}}}", Encoding.UTF8, Constants.ContentTypes.Json);
		return browser.PostAsync(Constants.Paths.Rpc, content);
	}

	public static async Task<JsonDocument> RpcAsync(HttpClient browser, string method = "client.hello", string? requestId = null)
	{
		using var response = await PostRpcAsync(browser, method, requestId);
		return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
	}

	public static int ErrorCode(JsonDocument answer) => answer.RootElement.GetProperty("error").GetProperty("code").GetInt32();

	/// <summary>An event stream past its opening link.status frame.</summary>
	public static async Task<SseClient> EventsAsync(HttpClient browser, string? lastEventId = null)
	{
		var events = await SseClient.OpenAsync(browser, Constants.Paths.Events,
			lastEventId is null ? null : r => r.Headers.Add(Constants.Headers.LastEventId, lastEventId));
		await events.NextDataAsync();
		return events;
	}

	public static MultipartFormDataContent Upload(int bytes) => new()
	{
		{ new StringContent("node-1"), Constants.Attachments.NodeIdField },
		{ new ByteArrayContent(new byte[bytes]), Constants.Attachments.FileField, "a.bin" },
	};

	public async ValueTask DisposeAsync()
	{
		AliceBrowser.Dispose();
		BobBrowser.Dispose();
		await Factory.DisposeAsync();
	}
}
