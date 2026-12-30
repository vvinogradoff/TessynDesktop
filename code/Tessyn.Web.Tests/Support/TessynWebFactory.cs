using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.Hosting;
using Tessyn.Web.Link;

namespace Tessyn.Web.Tests.Support;

/// <summary>Test host with a known login, link token and tweakable settings. The login is the administrator's account; <see cref="AddAccount"/> makes others.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TessynWebFactory : WebApplicationFactory<Program>
{
	public const string Email = "vitaly@example.test";
	public const string Password = "correct horse battery staple";
	public const string LinkToken = "test-link-token-0123456789";
	public const string DaemonName = "TESTPC";

	/// <summary>The push service the tests subscribe with; remove <c>TessynWeb:Push:AllowedHosts:0</c> for the built-in list.</summary>
	public const string PushHost = "push.example.test";
	public const string ClientHeader = "X-Tessyn-Client";

	/// <summary>Test-only header: the host copies it into Connection.RemoteIpAddress (TestServer has no real peer address).</summary>
	public const string RemoteIpHeader = "X-Test-Remote-Ip";

	public const string PublicBaseUrl = "https://tessyn.example";
	public const string AdminMailbox = "admin@example.test";

	private const int TestIterations = 1000;
	private static readonly string PasswordHash = new PasswordHasher().Hash(Password, TestIterations);

	private readonly Dictionary<string, string> _settings = new();
	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-web-tests-" + Guid.NewGuid().ToString("N"));

	public TessynWebFactory()
	{
		Set("TessynWeb:Auth:Email", Email);
		Set("TessynWeb:Auth:PasswordHash", PasswordHash);
		Set("TessynWeb:Link:TokenSha256", LinkTokenSha256());
		Set("TessynWeb:DataProtectionKeysPath", Path.Combine(_root, "keys"));
		// The default folder is shared by every host on this PC, and one whose clock was moved forward sweeps the uploads of the others.
		Set("TessynWeb:Attachments:BlobDirectory", Path.Combine(_root, "blobs"));
		Set("TessynWeb:Push:AllowedHosts:0", PushHost);
	}

	public IFileProvider? SpaFiles { get; set; }
	public TimeProvider? Time { get; set; }

	/// <summary>Replaces the Web Push sender (the tests never reach a real push service).</summary>
	public Push.IPushSender? PushSender { get; set; }

	/// <summary>Replaces the mail server; without it mails go to <see cref="PickupDirectory"/> when registration is set up.</summary>
	public Mail.IMailSender? MailSender { get; set; }

	/// <summary>Also receives everything the server logs.</summary>
	public ILoggerProvider? Logs { get; set; }

	public string PickupDirectory => Path.Combine(_root, "mail");

	/// <summary>Opens registration and writes the mails as files into <see cref="PickupDirectory"/>.</summary>
	public TessynWebFactory WithRegistration()
	{
		Set("TessynWeb:Registration:Enabled", "true");
		Set("TessynWeb:Registration:PublicBaseUrl", PublicBaseUrl);
		Set("TessynWeb:Registration:AdminEmail", AdminMailbox);
		Set("TessynWeb:Smtp:From", "noreply@example.test");
		return Set("TessynWeb:Smtp:PickupDirectory", PickupDirectory);
	}

	public static string HashFor(string password)
	{
		return new PasswordHasher().Hash(password, TestIterations);
	}

	/// <summary>Points this host at another host's key ring and state files, as a restart (or a second instance) would.</summary>
	public TessynWebFactory SharingStateWith(TessynWebFactory other)
	{
		Set("TessynWeb:DataProtectionKeysPath", other._settings["TessynWeb:DataProtectionKeysPath"]);
		return this;
	}

	public static string LinkTokenSha256()
	{
		return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(LinkToken)));
	}

	public TessynWebFactory Set(string key, string value)
	{
		_settings[key] = value;
		return this;
	}

	public TessynWebFactory Without(string key)
	{
		_settings.Remove(key);
		return this;
	}

	public AccountStore Accounts => Services.GetRequiredService<AccountStore>();

	/// <summary>The account made from the configured login.</summary>
	public Account Administrator => Accounts.GetAll().Single(a => a.IsAdmin);

	public AccountRuntime AdministratorRuntime => RuntimeOf(Administrator.Id);

	public AccountRuntime RuntimeOf(string accountId)
	{
		var account = Accounts.Find(accountId) ?? throw new InvalidOperationException("No such account");
		// Given back at once: a test drives the relay between requests, and runs the housekeeping itself.
		using var lease = Services.GetRequiredService<AccountRuntimes>().Lease(account);
		return lease.Runtime;
	}

	/// <summary>Puts another account straight into the store, as if it had registered, confirmed and been decided on.</summary>
	public TestAccount AddAccount(string email, AccountStatus status = AccountStatus.Approved, bool isAdmin = false)
	{
		var tokens = Services.GetRequiredService<SecretTokens>();
		var account = new TestAccount(Guid.NewGuid().ToString("N"), email, "password of " + email, tokens.Create());
		var now = Services.GetRequiredService<TimeProvider>().GetUtcNow();
		var added = Accounts.TryAdd(new Account
		{
			Id = account.Id,
			Email = email,
			Name = "Test " + email,
			Status = status,
			IsAdmin = isAdmin,
			PasswordHash = status == AccountStatus.Unconfirmed ? null : HashFor(account.Password),
			Epoch = tokens.Create(),
			LinkTokenSha256 = tokens.HashOf(account.LinkToken),
			LinkTokenCreatedUtc = now,
			CreatedUtc = now,
			ConfirmedUtc = status == AccountStatus.Unconfirmed ? null : now,
		});
		return added ? account : throw new InvalidOperationException($"{email} already has an account");
	}

	/// <summary>An https client (the auth cookie is Secure) that keeps cookies and sends the CSRF header.</summary>
	/// <param name="followRedirects">Off for a request body that is sent in pieces: following redirects reads the whole body before sending.</param>
	public HttpClient CreateBrowser(bool followRedirects = true)
	{
		var client = CreateClient(new WebApplicationFactoryClientOptions
		{
			BaseAddress = new Uri("https://localhost"),
			HandleCookies = true,
			AllowAutoRedirect = followRedirects,
		});
		client.DefaultRequestHeaders.Add(ClientHeader, Constants.Headers.ClientValue);
		return client;
	}

	/// <summary>A browser signed in as the administrator.</summary>
	public Task<HttpClient> CreateLoggedInBrowserAsync()
	{
		return CreateLoggedInBrowserAsync(Email, Password);
	}

	public Task<HttpClient> CreateLoggedInBrowserAsync(TestAccount account)
	{
		return CreateLoggedInBrowserAsync(account.Email, account.Password);
	}

	private async Task<HttpClient> CreateLoggedInBrowserAsync(string email, string password)
	{
		var client = CreateBrowser();
		var response = await client.PostAsJsonAsync(Constants.Paths.Login, new Models.LoginRequest(email, password));
		response.EnsureSuccessStatusCode();
		return client;
	}

	public HttpClient CreateDaemonHttp()
	{
		return CreateClient();
	}

	protected override void ConfigureWebHost(IWebHostBuilder builder)
	{
		foreach (var (key, value) in _settings)
			builder.UseSetting(key, value);

		builder.ConfigureTestServices(services =>
		{
			services.AddTransient<Microsoft.AspNetCore.Hosting.IStartupFilter, RemoteIpStartupFilter>();
			if (SpaFiles is not null)
				services.AddSingleton(new SpaFiles(SpaFiles));
			if (Time is not null)
				services.AddSingleton(Time);
			if (PushSender is not null)
				services.AddSingleton(PushSender);
			if (MailSender is not null)
				services.AddSingleton(MailSender);
			if (Logs is not null)
				services.AddSingleton(Logs);
		});
	}

	protected override void Dispose(bool disposing)
	{
		base.Dispose(disposing);
		if (disposing && Directory.Exists(_root))
		{
			try
			{
				Directory.Delete(_root, true);
			}
			catch (IOException)
			{
				// Best effort cleanup of temp keys.
			}
		}
	}
}

/// <summary>Lets a test choose the connection's remote address per request.</summary>
file sealed class RemoteIpStartupFilter : Microsoft.AspNetCore.Hosting.IStartupFilter
{
	public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next)
	{
		return app =>
		{
			app.Use((context, pipeline) =>
			{
				if (context.Request.Headers.TryGetValue(TessynWebFactory.RemoteIpHeader, out var ip)
					&& System.Net.IPAddress.TryParse(ip.ToString(), out var address))
					context.Connection.RemoteIpAddress = address;
				return pipeline(context);
			});
			next(app);
		};
	}
}
