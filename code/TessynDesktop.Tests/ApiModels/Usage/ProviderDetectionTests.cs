using System.Net;
using System.Text;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.UsageTracking;

/// <summary>TC.AM.87: provider detection by host (FR.34.28).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ProviderDetectionTests
{
	private static string? Detect(string url) =>
		ProviderUsageService.DetectProvider(new ApiModelDefinition { EndpointUrl = url })?.Id;

	[Theory]
	[InlineData("https://api.venice.ai/api/v1/chat/completions", "venice")]
	[InlineData("https://API.Venice.AI/api/v1", "venice")]
	[InlineData("https://api.venice.ai:8443/anything/at/all", "venice")]
	[InlineData("https://openrouter.ai/api/v1/chat/completions", "openrouter")]
	[InlineData("https://eu.openrouter.ai/api/v1/chat/completions", "openrouter")]
	[InlineData("https://OpenRouter.AI:443/api/v1", "openrouter")]
	public void TC_AM_87_TrackedHosts_AreDetected_IgnoringCasePortAndPath(string url, string expected) =>
		Assert.Equal(expected, Detect(url));

	[Theory]
	[InlineData("https://api.openai.com/v1/chat/completions")]
	[InlineData("https://notopenrouter.ai/api/v1")]
	[InlineData("https://openrouter.ai.evil.example/api/v1")]
	[InlineData("https://venice.ai/api/v1")]
	[InlineData("https://eu.api.venice.ai/api/v1")]
	[InlineData("http://localhost:11434/v1")]
	[InlineData("not a url")]
	[InlineData("")]
	public void TC_AM_87_AnyOtherHost_IsUntracked(string url) =>
		Assert.Null(Detect(url));

	[Fact]
	public void TC_AM_87_NullModel_IsUntracked() =>
		Assert.Null(ProviderUsageService.DetectProvider(null));

	[Fact]
	public void TC_AM_87_OneList_FirstHostMatchWins()
	{
		var ids = Constants.ApiModels.Usage.Providers.Select(p => p.Id).ToArray();
		Assert.Equal(["venice", "openrouter"], ids);

		// The detector walks that very list: removing no entry changes the answer, and every entry's own host resolves to itself.
		foreach (var provider in Constants.ApiModels.Usage.Providers)
			Assert.Equal(provider.Id, Detect($"https://{provider.Host}/x"));
	}

	[Fact]
	public void TC_AM_87_Service_HandlesOnlyDefinedTrackedModels()
	{
		using var env = new UsageEnv();

		Assert.True(env.Service.Handles(UsageEnv.Venice));
		Assert.True(env.Service.Handles("API:VENICE-4"));
		Assert.True(env.Service.Handles(UsageEnv.OpenRouter));
		Assert.False(env.Service.Handles(UsageEnv.Untracked));
		Assert.False(env.Service.Handles("api:unknown"));
		Assert.False(env.Service.Handles("default"));
	}
}

/// <summary>TC.AM.88: the provider key never leaves the key store (FR.34.4, FR.34.26, FR.34.28).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ProviderKeyNeverLeavesTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "usage-key-" + Guid.NewGuid().ToString("N"));

	public void Dispose()
	{
		if (Directory.Exists(_dir))
			Directory.Delete(_dir, recursive: true);
	}

	[Fact]
	public async Task TC_AM_88_TheServiceAsksTheStoreToGet_AndNeverReadsAKey()
	{
		using var env = new UsageEnv();
		env.Keys.Respond(UsageEnv.VeniceUrlPart, 200, UsageEnv.VeniceBody(40, 10));
		env.Keys.Respond(UsageEnv.OpenRouterKeyUrlPart, 200, UsageEnv.OpenRouterKeyBody(10, 1, 2));

		await env.Get(UsageEnv.Venice);
		await env.Get(UsageEnv.OpenRouter);

		Assert.Equal(0, env.Keys.Loads);
		var requests = env.Keys.Requests;
		Assert.Contains(requests, r => r.Name == "venice-test" && r.Url == "https://api.venice.ai/api/v1/api_keys/rate_limits");
		Assert.Contains(requests, r => r.Name == "or-test" && r.Url == "https://openrouter.ai/api/v1/key");
	}

	[Fact]
	public void TC_AM_88_TheStoreAnswerType_CarriesOnlyStatusAndBody()
	{
		var properties = typeof(ApiKeyStoreResponse).GetProperties().Select(p => p.Name).Order().ToArray();
		Assert.Equal(["Body", "StatusCode"], properties);
	}

	[Fact]
	public async Task TC_AM_88_RealStore_SendsTheBearerHeader_AndAnswersOnlyStatusAndBody()
	{
		const string key = "sk-test-0123456789abcdef";
		using var listener = new LoopbackListener();
		var store = new ApiKeyStore(Path.Combine(_dir, "keys.bin"));
		store.Save("venice-test", key);

		var response = await store.GetAuthorizedAsync("venice-test", listener.Url + "api/v1/api_keys/rate_limits", CancellationToken.None);

		Assert.Equal($"Bearer {key}", listener.AuthorizationHeader);
		Assert.Equal("GET", listener.Method);
		Assert.Equal("/api/v1/api_keys/rate_limits", listener.Path);
		Assert.Equal(200, response.StatusCode);
		Assert.Equal("{\"data\":{}}", response.Body);
		Assert.DoesNotContain(key, response.ToString());
	}

	[Fact]
	public async Task TC_AM_88_RealStore_AMissingKey_MakesNoRequest_AndAnswersMinusOne()
	{
		using var listener = new LoopbackListener();
		var store = new ApiKeyStore(Path.Combine(_dir, "keys.bin"));

		var response = await store.GetAuthorizedAsync("absent", listener.Url + "x", CancellationToken.None);

		Assert.Equal(-1, response.StatusCode);
		Assert.Null(response.Body);
		Assert.Equal(0, listener.Requests);
	}

	[Fact]
	public async Task TC_AM_88_RealStore_A401_IsReportedAsStatus401()
	{
		using var listener = new LoopbackListener(status: 401, body: "{\"error\":\"bad key\"}");
		var store = new ApiKeyStore(Path.Combine(_dir, "keys.bin"));
		store.Save("venice-test", "sk-test-rejected");

		var response = await store.GetAuthorizedAsync("venice-test", listener.Url + "x", CancellationToken.None);

		Assert.Equal(401, response.StatusCode);
	}

	/// <summary>A one-purpose loopback HTTP server recording the last request's method, path and Authorization header.</summary>
	private sealed class LoopbackListener : IDisposable
	{
		private readonly HttpListener _listener = new();
		private readonly CancellationTokenSource _cts = new();
		private readonly int _status;
		private readonly string _body;
		private int _requests;

		public LoopbackListener(int status = 200, string body = "{\"data\":{}}")
		{
			_status = status;
			_body   = body;

			// A free loopback port: probe by binding a TcpListener first, then reuse the number for the HttpListener.
			for (var attempt = 0; attempt < 20; attempt++)
			{
				var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
				probe.Start();
				var port = ((IPEndPoint)probe.LocalEndpoint).Port;
				probe.Stop();

				var prefix = $"http://127.0.0.1:{port}/";
				_listener.Prefixes.Clear();
				_listener.Prefixes.Add(prefix);
				try
				{
					_listener.Start();
					Url = prefix;
					break;
				}
				catch (HttpListenerException)
				{
				}
			}

			Assert.False(string.IsNullOrEmpty(Url), "no free loopback port for the fake provider");
			_ = Task.Run(Serve);
		}

		public string Url { get; } = string.Empty;
		public string? AuthorizationHeader { get; private set; }
		public string? Method { get; private set; }
		public string? Path { get; private set; }
		public int Requests => Volatile.Read(ref _requests);

		private async Task Serve()
		{
			while (!_cts.IsCancellationRequested)
			{
				HttpListenerContext context;
				try
				{
					context = await _listener.GetContextAsync();
				}
				catch (Exception)
				{
					return;
				}

				AuthorizationHeader = context.Request.Headers["Authorization"];
				Method              = context.Request.HttpMethod;
				Path                = context.Request.Url?.AbsolutePath;
				Interlocked.Increment(ref _requests);

				var bytes = Encoding.UTF8.GetBytes(_body);
				context.Response.StatusCode  = _status;
				context.Response.ContentType = "application/json";
				context.Response.OutputStream.Write(bytes, 0, bytes.Length);
				context.Response.Close();
			}
		}

		public void Dispose()
		{
			_cts.Cancel();
			_listener.Close();
		}
	}
}
