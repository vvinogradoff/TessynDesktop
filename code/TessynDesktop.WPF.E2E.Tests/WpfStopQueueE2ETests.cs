using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Windows.Automation;
using TessynDesktop.Client;
using TessynDesktop.Models.Remote;
using TessynDesktop.Tests.ApiModels.Routing;

namespace TessynDesktop.WPF.E2E.Tests;

/// <summary>
/// TC.ST.01.11-13 (FR.12.38, FR.12.40): Stop and the queue strip of the BUILT WPF app against the BUILT daemon host
/// (<c>TessynDesktop.exe --background</c>) on a temp data root, with a fake <c>claude</c> behind the daemon's <c>ClaudePath</c>: the real stop
/// service, turn queue and streaming process.
/// </summary>
/// <remarks>Created by Claude</remarks>
[Collection("wpf-app-e2e")]
public sealed class WpfStopQueueE2ETests : IDisposable
{
	private const string InputName = "Prompt input";
	private const string RemoveName = "Remove queued message";
	private const string SendNowName = "Send now (into the running turn)";

	private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(90);
	private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);

	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-st-e2e-" + Guid.NewGuid().ToString("N"));
	private readonly string _work = Path.Combine(Path.GetTempPath(), "tessyn-st-work-" + Guid.NewGuid().ToString("N"));   // not under the data root
	private readonly string _daemonFile;
	private readonly string _instance = "st" + Guid.NewGuid().ToString("N")[..8];
	private readonly HangingClaudeCli _hanging = new();
	private readonly FakeClaudeCli _injecting = new();
	private readonly UiAutomationClicker _clicker = new();
	private readonly AppProcessHarness _app;
	private Process? _host;
	private Process? _window;

	public WpfStopQueueE2ETests()
	{
		Directory.CreateDirectory(_root);
		Directory.CreateDirectory(_work);
		_daemonFile = Path.Combine(_root, "daemon.json");
		_app = new AppProcessHarness(_root, _daemonFile);
	}

	public void Dispose()
	{
		if (_window != null)
			_app.Stop(_window);
		if (_host is { HasExited: false })
			_host.Kill(entireProcessTree: true);
		_host?.Dispose();
		_hanging.Dispose();
		_injecting.Dispose();
		foreach (var folder in new[] { _work, _root })
		{
			try { Directory.Delete(folder, recursive: true); }
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
		}
	}

	[Fact]
	public async Task TC_ST_01_11_StopWithAQueue_RemovesOneMessage_StopsTheRest_AndNothingStartsAfterwards()
	{
		var nodeId = await StartAsync(_hanging.ClaudePath, streaming: false);
		await SendAsync("HANGHERE first message");
		await WaitAsync(() => _hanging.Runs().Count == 1, "the first turn running");
		await SendAsync("second queued message");
		await SendAsync("third queued message");

		await WaitAsync(() => ButtonCount(RemoveName) == 2, "two rows in the queue strip");
		await WaitAsync(() => _app.ReadLog().Contains("2 queued", StringComparison.Ordinal), "the live row with 2 queued");

		Assert.True(await _clicker.ClickAsync(_window!, RemoveName, StepTimeout), "Remove was not found. Log:\n" + _app.ReadLog());
		await WaitAsync(() => ButtonCount(RemoveName) == 1, "one row left after Remove");

		Assert.True(await _clicker.ClickAsync(_window!, "Stop", StepTimeout), "Stop was not found. Log:\n" + _app.ReadLog());
		await WaitAsync(() => HasElement("Stopped. 1 message not sent."), "the Stop notice");
		await WaitAsync(() => !_clicker.Exists(_window!, "Stop"), "the session idle (no Stop button)");
		await WaitAsync(() => ButtonCount(RemoveName) == 0, "the strip gone");

		await Task.Delay(TimeSpan.FromSeconds(10));
		Assert.Single(_hanging.Runs());

		await using var client = await ConnectAsync();
		Assert.False((await client.SessionGetAsync(nodeId)).State.Running);
		var lines = (await client.SessionEntriesAsync(nodeId, limit: 200)).Entries.Select(e => e.Content)
			.Where(c => c.StartsWith("[Stopped] Not sent (1)", StringComparison.Ordinal)).ToList();
		// Remove writes its own line for the message it drops (FR.12.40); the Stop writes one for the message still queued.
		Assert.Equal(2, lines.Count);
		Assert.Contains("second queued message", lines[0], StringComparison.Ordinal);
		Assert.Contains("third queued message", lines[1], StringComparison.Ordinal);
	}

	[Fact]
	public async Task TC_ST_01_12_StopIsNotShownOnAnIdleSessionWithoutWorkers()
	{
		await StartAsync(_hanging.ClaudePath, streaming: false);

		Assert.True(await _clicker.SetTextAsync(_window!, InputName, "typed, not sent", StepTimeout));
		Assert.True(_clicker.Exists(_window!, "Send"), "Send should be shown");
		Assert.False(_clicker.Exists(_window!, "Stop"), "Stop must not be shown on an idle session");
	}

	[Fact]
	public async Task TC_ST_01_13_SendNowInjectsTheQueuedMessageIntoTheRunningStreamingTurn()
	{
		_injecting.TurnMode = "absorb:1";
		var nodeId = await StartAsync(_injecting.ClaudePath, streaming: true);
		await SendAsync("first message");
		await WaitAsync(() => _app.ReadLog().Contains("1 tool(s)", StringComparison.Ordinal), "the turn in a tool call");

		await SendAsync("second correction");
		await WaitAsync(() => ButtonCount(SendNowName) == 1, "a queued row offering Send now into the running turn");
		Assert.True(await _clicker.ClickAsync(_window!, SendNowName, StepTimeout), "Send now was not found. Log:\n" + _app.ReadLog());

		await using var client = await ConnectAsync();
		await WaitAsync(async () => (await client.SessionEntriesAsync(nodeId, limit: 200)).Entries.Any(e => e.Content.Contains("saw: second correction", StringComparison.Ordinal)),
			"the answer that saw the injected message");
		await WaitAsync(async () => !(await client.SessionGetAsync(nodeId)).State.Running, "the turn ended");
		await WaitAsync(() => ButtonCount(SendNowName) == 0 && !_clicker.Exists(_window!, "Stop"), "an empty strip and an idle session");

		var entries = (await client.SessionEntriesAsync(nodeId, limit: 200)).Entries.Select(e => e.Content).ToList();
		// The daemon marks the injection either on a USER entry or on a SYSTEM line (the final form of TC.ST.01.13 is the daemon's).
		Assert.Contains(entries, c => c.Contains("(sent during the turn)", StringComparison.Ordinal) || c.StartsWith("[Sent now] into the running turn", StringComparison.Ordinal));
		Assert.Single(entries, c => c.Contains("saw: ", StringComparison.Ordinal));
		Assert.Equal(2, _injecting.StdinLines().Count);   // the first prompt and the injected line, both into one process
		Assert.Single(_injecting.Runs(), r => r.Record.Args.Contains("stream-json", StringComparison.Ordinal));   // one process (the daemon also asks `auth status`)
	}

	// ── setup ──────────────────────────────────────────────────────────────────

	private async Task<string> StartAsync(string claudePath, bool streaming)
	{
		File.WriteAllText(Path.Combine(_root, "appsettings.json"), JsonSerializer.Serialize(new { ClaudePath = claudePath }));
		await StartHostAsync();

		string nodeId, directoryId;
		await using (var client = await ConnectAsync())
		{
			var directory = await client.TreeAddDirectoryAsync(_work);
			directoryId = directory.DirectoryId;
			nodeId = (await client.TreeCreateSessionAsync(directoryId, "Stop me")).Session.Id;
			if (streaming)
				await client.SessionSetStreamingAsync(nodeId, true);
		}

		var clients = Directory.CreateDirectory(Path.Combine(_root, "clients"));
		File.WriteAllText(Path.Combine(clients.FullName, "wpf.json"), $"{{\"lastSelectedNodeId\":\"{nodeId}\",\"expandedNodeIds\":[\"{directoryId}\"]}}");

		_window = _app.Start();
		Assert.True(await _app.WaitForLogAsync(_window, StartTimeout, "Connected to daemon run", $"Session {nodeId} opened", "click-to-first-paint"),
			"The app did not open the session. Log:\n" + _app.ReadLog());
		return nodeId;
	}

	private async Task SendAsync(string text)
	{
		Assert.True(await _clicker.SetTextAsync(_window!, InputName, text, StepTimeout), "The prompt input was not found. Log:\n" + _app.ReadLog());
		Assert.True(await _clicker.ClickAsync(_window!, "Send", StepTimeout), "The Send button was not found. Log:\n" + _app.ReadLog());
	}

	private async Task StartHostAsync()
	{
		var exe = FindHostExe();
		var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)!, RedirectStandardError = true };
		foreach (var argument in new[] { "--background", "--data-root", _root, "--daemon-file", _daemonFile, "--instance", _instance })
			info.ArgumentList.Add(argument);
		info.Environment.Remove("CLAUDE_CONFIG_DIR");
		_host = Process.Start(info)!;
		await WaitAsync(() => File.Exists(_daemonFile) || _host.HasExited, "daemon.json");
		Assert.False(_host.HasExited, "The host ended at once. Log:\n" + ReadHostLog());
	}

	private async Task<TessynClient> ConnectAsync()
	{
		var discovered = await new DaemonDiscovery(_daemonFile).DiscoverAsync();
		Assert.Equal(DaemonDiscoveryStatus.Found, discovered.Status);
		var client = new TessynClient(discovered.Daemon!);
		await client.ConnectAsync();
		return client;
	}

	private static string FindHostExe()
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
		{
			var bin = Path.Combine(dir.FullName, "TessynDesktop", "bin");
			if (!Directory.Exists(bin))
				continue;

			var newest = Directory.EnumerateFiles(bin, "TessynDesktop.exe", SearchOption.AllDirectories)
				.Where(f => File.Exists(Path.ChangeExtension(f, ".dll")))
				.OrderByDescending(File.GetLastWriteTimeUtc)
				.FirstOrDefault();
			if (newest != null)
				return newest;
		}

		throw new FileNotFoundException("The built TessynDesktop.exe (the daemon host) was not found; build code/TessynDesktop.sln first.");
	}

	// ── waiting and UI Automation ──────────────────────────────────────────────

	private Task WaitAsync(Func<bool> condition, string what) => WaitAsync(() => Task.FromResult(condition()), what);

	private async Task WaitAsync(Func<Task<bool>> condition, string what)
	{
		var deadline = DateTime.UtcNow + StartTimeout;
		while (DateTime.UtcNow < deadline)
		{
			if (await condition())
				return;
			await Task.Delay(250);
		}

		Assert.Fail($"Timed out waiting for {what}.\nApp log:\n{_app.ReadLog()}\nHost log (tail):\n{ReadHostLog()}");
	}

	private AutomationElementCollection? Elements(Condition condition)
	{
		var hwnd = new AppWindowFinder().Find(_window!.Id);
		try
		{
			return hwnd == IntPtr.Zero ? null : AutomationElement.FromHandle(hwnd).FindAll(TreeScope.Descendants, condition);
		}
		catch (ElementNotAvailableException)
		{
			return null;
		}
	}

	private int ButtonCount(string name) => Elements(new AndCondition(
		new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
		new PropertyCondition(AutomationElement.NameProperty, name)))?.Count ?? -1;

	private bool HasElement(string name) => Elements(new PropertyCondition(AutomationElement.NameProperty, name)) is { Count: > 0 };

	private string ReadHostLog()
	{
		var dir = Path.Combine(_root, "logs");
		if (!Directory.Exists(dir))
			return "(no log directory)";

		var text = new StringBuilder();
		foreach (var file in Directory.EnumerateFiles(dir).Where(f => !Path.GetFileName(f).StartsWith("wpf-", StringComparison.Ordinal)).OrderBy(f => f, StringComparer.Ordinal))
		{
			using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			using var reader = new StreamReader(stream);
			text.Append(reader.ReadToEnd());
		}

		var all = text.ToString();
		return all.Length <= 20_000 ? all : all[^20_000..];
	}
}
