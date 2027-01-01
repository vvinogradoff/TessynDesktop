using System.Diagnostics;
using Xunit.Abstractions;

namespace Tessyn.Web.E2E.Tests.Harness;

/// <summary>Tessyn.Web as a child process on Kestrel (Development, the production SPA from wwwroot), with a state directory of its own.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class WebServerProcess : IDisposable
{
	private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);

	private readonly Process _process;

	private WebServerProcess(Process process, string url, string stateDirectory)
	{
		_process = process;
		Url = url;
		StateDirectory = stateDirectory;
	}

	public string Url { get; }

	/// <summary>Deleted when the server is disposed.</summary>
	public string StateDirectory { get; }

	/// <summary>The folder of the SPA project, where npm and Playwright run.</summary>
	public static string ClientApp => Path.Combine(WebRoot, "ClientApp");

	private static string WebRoot => Path.Combine(RepoRoot(), "code", "Tessyn.Web");

	/// <summary>Starts the server and waits until it answers. <paramref name="settings"/> are environment variables; the state directory is passed to them.</summary>
	public static async Task<WebServerProcess> StartAsync(int port, Func<string, IReadOnlyDictionary<string, string>> settings, ITestOutputHelper output)
	{
		var dll = Path.Combine(WebRoot, "bin", "Debug", "net10.0", "Tessyn.Web.dll");
		Assert.True(File.Exists(dll), $"Build Tessyn.Web first: {dll}");
		if (!File.Exists(Path.Combine(WebRoot, "wwwroot", "index.html")))
			Assert.Equal(0, await CommandLine.RunAsync(["npm", "run", "build"], ClientApp, new Dictionary<string, string>(), output));

		var state = Path.Combine(Path.GetTempPath(), "tessyn-fullstack-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(state);

		var url = $"http://127.0.0.1:{port}";
		var info = new ProcessStartInfo("dotnet", $"\"{dll}\"")
		{
			WorkingDirectory = WebRoot,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
		};
		info.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
		info.Environment["ASPNETCORE_URLS"] = url;
		info.Environment["TessynWeb__DataProtectionKeysPath"] = Path.Combine(state, "keys");
		info.Environment["TessynWeb__Attachments__BlobDirectory"] = Path.Combine(state, "blobs");
		foreach (var (key, value) in settings(state))
			info.Environment[key] = value;

		var process = Process.Start(info)!;
		process.OutputDataReceived += (_, e) => { if (e.Data is not null) output.WriteLine("[web] " + e.Data); };
		process.ErrorDataReceived += (_, e) => { if (e.Data is not null) output.WriteLine("[web!] " + e.Data); };
		process.BeginOutputReadLine();
		process.BeginErrorReadLine();

		var server = new WebServerProcess(process, url, state);
		try
		{
			await server.WaitUntilHealthyAsync();
			return server;
		}
		catch
		{
			server.Dispose();
			throw;
		}
	}

	public void Dispose()
	{
		if (!_process.HasExited)
		{
			_process.Kill(true);
			_process.WaitForExit();
		}

		_process.Dispose();
		try
		{
			Directory.Delete(StateDirectory, true);
		}
		catch (IOException)
		{
			// Temp state only.
		}
	}

	private static string RepoRoot()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "code", "TessynDesktop.sln")))
			dir = dir.Parent;

		return dir?.FullName ?? throw new InvalidOperationException("Repository root not found");
	}

	private async Task WaitUntilHealthyAsync()
	{
		using var probe = new HttpClient { BaseAddress = new Uri(Url) };
		var deadline = DateTime.UtcNow + StartTimeout;
		while (true)
		{
			if (_process.HasExited)
				throw new InvalidOperationException($"The server stopped at start (exit code {_process.ExitCode}); see the [web] lines");

			try
			{
				if ((await probe.GetAsync("/healthz")).IsSuccessStatusCode)
					return;
			}
			catch (HttpRequestException)
			{
				// Not up yet.
			}

			if (DateTime.UtcNow > deadline)
				throw new TimeoutException("Server did not become healthy");

			await Task.Delay(250);
		}
	}
}
