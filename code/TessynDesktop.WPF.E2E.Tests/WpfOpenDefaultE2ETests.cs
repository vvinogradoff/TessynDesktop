using System.Diagnostics;
using System.Text.Json.Nodes;
using TessynDesktop.Services;
using TessynDesktop.Tests.Client;
using TessynDesktop.Tests.Services;

namespace TessynDesktop.WPF.E2E.Tests;

/// <summary>
/// End to end for opening a named file in the OS default app (FR.26.10, TC.LK.82 to TC.LK.85): the BUILT WPF app against a real loopback daemon, in a
/// <c>--test-window</c> run where the launcher starts nothing and logs the path it was asked to open. Not run by the worker (needs the elevated runner).
/// </summary>
/// <remarks>Created by Claude</remarks>
public abstract class OpenDefaultE2EBase : IDisposable
{
	protected const int Ctrl = 2;    // DevTools modifier bits
	protected const int Shift = 8;

	private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
	private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);

	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-wpf-opendefault-e2e-" + Guid.NewGuid().ToString("N"));
	private readonly FocusRefsEnv _env = new();
	private readonly ClientTestHost _host;
	private readonly AppProcessHarness _app;
	private readonly string _main;

	protected OpenDefaultE2EBase(string? previewsJson)
	{
		Directory.CreateDirectory(_root);
		Plan = _env.WriteFile("out/plan.md", "# The plan\n\nOpened in the OS default app.\n");
		Song = _env.WriteFile("out/song.mp3", "ID3 not really audio");
		Script = _env.WriteFile("out/run.ps1", "Write-Host 'never started by Tessyn'\n");
		_env.WriteBodies("what did you produce?", $"The plan is {Plan} and the song is {Song} and the script is {Script} end.");
		_main = _env.Session.NodeId;

		var activity = new ActivityByNodeService();
		var states = new SessionStateBuilder(_env.Base.Registry, TestEngines.Claude(new StubStreamingManager()), _env.Attention, activity);
		var tree = new TreeRemoteRpcModule(new RemoteTreeReader(_env.Base.Settings), _env.Base.Registry, states, activity, new TreeVersionTracker(),
			new FakeDirectoryLabelService(), new InProcFakeIndexService(), new FakeSessionSearchService());
		_host = new ClientTestHost((run, log) => new TdcpDispatcher([new ClientRpcModule(runInfo: run, eventLog: log), .. _env.Modules, tree, new CatalogTestModule([])]));

		var tokens = new TdcpTokenStore(Path.Combine(_root, "tdcp-token.dat"));
		tokens.Save(ClientTestHost.Token);
		var daemonFile = Path.Combine(_root, "daemon.json");
		new DaemonDiscoveryFile(_host.RunInfo, tokens, daemonFile).Write(_host.Port);

		var clients = Directory.CreateDirectory(Path.Combine(_root, "clients"));
		var previews = previewsJson == null ? string.Empty : $",\"previews\":{{\"version\":1,\"data\":{previewsJson}}}";
		File.WriteAllText(Path.Combine(clients.FullName, "wpf.json"),
			$"{{\"lastSelectedNodeId\":\"{_main}\",\"expandedNodeIds\":[\"{_env.Base.Directory.NodeId}\"],\"sections\":{{\"layout\":{{\"version\":1,\"data\":{{\"treeCollapsed\":true}}}}{previews}}}}}");
		_app = new AppProcessHarness(_root, daemonFile);
	}

	protected string Plan { get; }

	protected string Song { get; }

	protected string Script { get; }

	public void Dispose()
	{
		_host.Dispose();
		_env.Dispose();
		try
		{
			Directory.Delete(_root, recursive: true);
		}
		catch (IOException)
		{
			// WebView2 helper processes can hold the data folder for a moment; the folder is in %TEMP%.
		}
	}

	protected string Log => _app.ReadLog();

	protected async Task<(Process Process, CdpPage Page)> StartAsync()
	{
		var port = CdpPage.FreePort();
		var process = _app.Start(CdpPage.EnvironmentFor(port));
		Assert.True(await _app.WaitForLogAsync(process, StartTimeout, $"Session {_main} opened"), "The session did not open. Log:\n" + Log);
		var page = await CdpPage.ConnectAsync(port, "transcript.html", StartTimeout);
		await WaitAsync("the three paths to render inline", async () => (int)(await page.EvalAsync("document.querySelectorAll('.pth').length"))! == 3);
		return (process, page);
	}

	protected void Stop(Process process, CdpPage page)
	{
		page.Dispose();
		_app.Stop(process);
	}

	protected Task<bool> WaitForLogAsync(Process process, params string[] needles) => _app.WaitForLogAsync(process, StepTimeout, needles);

	/// <summary>The path number <paramref name="index"/> (0 plan, 1 song, 2 script) scrolled into view; the point to click.</summary>
	protected static async Task<(double X, double Y)> PointOfAsync(CdpPage page, int index)
	{
		var script = $"(() => {{ const e = document.querySelectorAll('.pth')[{index}]; e.scrollIntoView({{ block: 'center' }}); const r = e.getClientRects()[0]; return [r.left, r.top, r.bottom]; }})()";
		await page.EvalAsync(script);
		await Task.Delay(150);
		var a = (JsonArray)(await page.EvalAsync(script))!;
		return (a[0]!.GetValue<double>() + 6, (a[1]!.GetValue<double>() + a[2]!.GetValue<double>()) / 2);
	}

	private async Task WaitAsync(string what, Func<Task<bool>> condition)
	{
		var deadline = DateTime.UtcNow + StepTimeout;
		while (DateTime.UtcNow < deadline)
		{
			if (await condition())
				return;

			await Task.Delay(100);
		}

		Assert.Fail($"Expected: {what}. Log:\n{Log}");
	}
}

/// <summary>The default groups: nothing lifts the deny-list and no group sends a type to the OS.</summary>
/// <remarks>Created by Claude</remarks>
[Collection("wpf-app-e2e")]
public sealed class WpfOpenDefaultE2ETests : OpenDefaultE2EBase
{
	public WpfOpenDefaultE2ETests() : base(null)
	{
	}

	[Fact]
	public async Task TC_LK_82_CtrlShiftClick_on_a_path_opens_the_original_and_no_preview()
	{
		var (process, page) = await StartAsync();
		try
		{
			var at = await PointOfAsync(page, 0);
			await page.ClickAsync(at.X, at.Y, modifiers: Ctrl | Shift);

			Assert.True(await WaitForLogAsync(process, "Original open requested (test window, nothing started): " + Plan), "No launch was logged. Log:\n" + Log);
			Assert.DoesNotContain("Preview opened", Log);
			Assert.DoesNotContain("[ERR]", Log);
		}
		finally
		{
			Stop(process, page);
		}
	}

	[Fact]
	public async Task TC_LK_83_CtrlClick_on_an_mp3_goes_to_the_OS_and_never_to_a_preview()
	{
		var (process, page) = await StartAsync();
		try
		{
			var at = await PointOfAsync(page, 1);
			await page.ClickAsync(at.X, at.Y, modifiers: Ctrl);

			Assert.True(await WaitForLogAsync(process, "Original open requested (test window, nothing started): " + Song), "No launch was logged. Log:\n" + Log);
			Assert.DoesNotContain("Preview opened", Log);
			Assert.DoesNotContain("This file type has no preview", Log);
		}
		finally
		{
			Stop(process, page);
		}
	}

	[Fact]
	public async Task TC_LK_84_CtrlShiftClick_on_a_script_opens_its_folder_and_never_starts_it()
	{
		var (process, page) = await StartAsync();
		try
		{
			var at = await PointOfAsync(page, 2);
			await page.ClickAsync(at.X, at.Y, modifiers: Ctrl | Shift);

			Assert.True(await WaitForLogAsync(process, "Folder open requested (test window, nothing started): " + Script), "No folder open was logged. Log:\n" + Log);
			Assert.DoesNotContain("Original open requested (test window, nothing started): " + Script, Log);
			Assert.DoesNotContain("Preview opened", Log);
		}
		finally
		{
			Stop(process, page);
		}
	}

	[Fact]
	public async Task TC_LK_82_The_context_menu_of_a_path_offers_Open_in_default_app()
	{
		var (process, page) = await StartAsync();
		try
		{
			var at = await PointOfAsync(page, 1);
			await page.RightClickAsync(at.X, at.Y);

			Assert.False((bool)(await page.EvalAsync("document.querySelector('.cm [data-act=external]').hidden"))!, "the menu has no Open in default app entry");
			Assert.True((bool)(await page.EvalAsync("document.querySelector('.cm [data-act=system]').hidden"))!, "a path is not a link");
			await page.EvalAsync("document.querySelector('.cm [data-act=external]').click()");

			Assert.True(await WaitForLogAsync(process, "Original open requested (test window, nothing started): " + Song), "No launch was logged. Log:\n" + Log);
		}
		finally
		{
			Stop(process, page);
		}
	}
}

/// <summary>A group "Scripts" for ps1 with OS default OFF: the extension is registered, so the OS route launches it; a Ctrl+click would still preview.</summary>
/// <remarks>Created by Claude</remarks>
[Collection("wpf-app-e2e")]
public sealed class WpfOpenDefaultRegisteredExtensionE2ETests : OpenDefaultE2EBase
{
	public WpfOpenDefaultRegisteredExtensionE2ETests() : base("{\"groups\":[{\"id\":\"scripts\",\"name\":\"Scripts\",\"patterns\":\"ps1\",\"autoClose\":false,\"osDefault\":false}]}")
	{
	}

	[Fact]
	public async Task TC_LK_84_CtrlShiftClick_on_a_script_of_a_registered_extension_launches_it_with_its_association()
	{
		var (process, page) = await StartAsync();
		try
		{
			var at = await PointOfAsync(page, 2);
			await page.ClickAsync(at.X, at.Y, modifiers: Ctrl | Shift);

			Assert.True(await WaitForLogAsync(process, "Original open requested (test window, nothing started): " + Script), "No launch was logged. Log:\n" + Log);
			Assert.DoesNotContain("Folder open requested", Log);
		}
		finally
		{
			Stop(process, page);
		}
	}
}

/// <summary>A group "Docs" for md with OS default on: a markdown path never opens a preview.</summary>
/// <remarks>Created by Claude</remarks>
[Collection("wpf-app-e2e")]
public sealed class WpfOpenDefaultGroupE2ETests : OpenDefaultE2EBase
{
	public WpfOpenDefaultGroupE2ETests() : base("{\"groups\":[{\"id\":\"docs\",\"name\":\"Docs\",\"patterns\":\"md\",\"autoClose\":false,\"osDefault\":true},{\"id\":\"scripts\",\"name\":\"Scripts\",\"patterns\":\"ps1\",\"autoClose\":false,\"osDefault\":true}]}")
	{
	}

	[Fact]
	public async Task TC_LK_85_A_group_with_OS_default_opens_its_type_in_the_OS_with_no_preview_panel()
	{
		var (process, page) = await StartAsync();
		try
		{
			var at = await PointOfAsync(page, 0);
			await page.ClickAsync(at.X, at.Y, modifiers: Ctrl);

			Assert.True(await WaitForLogAsync(process, "Original open requested (test window, nothing started): " + Plan), "No launch was logged. Log:\n" + Log);
			Assert.DoesNotContain("Preview opened", Log);
		}
		finally
		{
			Stop(process, page);
		}
	}

	[Fact]
	public async Task TC_LK_85_A_script_in_such_a_group_opens_with_its_association_not_its_folder()
	{
		var (process, page) = await StartAsync();
		try
		{
			var at = await PointOfAsync(page, 2);
			await page.ClickAsync(at.X, at.Y, modifiers: Ctrl);

			Assert.True(await WaitForLogAsync(process, "Original open requested (test window, nothing started): " + Script), "No launch was logged. Log:\n" + Log);
			Assert.DoesNotContain("Folder open requested", Log);
		}
		finally
		{
			Stop(process, page);
		}
	}
}
