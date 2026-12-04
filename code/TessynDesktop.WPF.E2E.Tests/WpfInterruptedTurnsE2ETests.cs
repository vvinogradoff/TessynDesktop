using System.Diagnostics;
using System.Text;
using TessynDesktop.Tests.Services;

namespace TessynDesktop.WPF.E2E.Tests;

/// <summary>
/// End to end for FR.36.7 and FR.36.8 (UC.RCV.11, UC.RCV.12, TC.RCV.52): the BUILT app against <see cref="CodexE2EDaemon"/>, whose <c>general</c> settings section is the real one.
/// The <b>Resumed</b> label is read from the transcript page through the DevTools port (<see cref="CdpPage"/>, as the input navigation E2E does); the Settings section is driven through
/// UI Automation by the names of its controls, and what the daemon stored is read from its settings. WPF E2E windows are never active, so the tests wait on stored values and log lines.
/// <b>Explicitly-run project:</b> run it only through <c>tools\e2e\Run-WpfE2E.ps1</c> (NR.6).
/// </summary>
/// <remarks>Created by Claude</remarks>
[Collection("wpf-app-e2e")]
public sealed class WpfInterruptedTurnsE2ETests : IAsyncLifetime
{
	private const string ResumeBox = "Resume interrupted turns";
	private const string MaxAgeBox = "Maximum age of an interrupted turn (hours)";
	private const string AttemptsBox = "Resume attempts per turn";

	private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
	private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);

	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-wpf-resume-e2e-" + Guid.NewGuid().ToString("N"));
	private readonly UiAutomationClicker _clicker = new();
	private CodexE2EDaemon _daemon = null!;
	private AppProcessHarness _app = null!;

	public Task InitializeAsync()
	{
		Directory.CreateDirectory(_root);
		return Task.CompletedTask;
	}

	public async Task DisposeAsync()
	{
		if (_daemon != null)
			await _daemon.DisposeAsync();
		try
		{
			Directory.Delete(_root, recursive: true);
		}
		catch (IOException)
		{
			// WebView2 helper processes can hold the data folder for a moment; the folder is in %TEMP%.
		}
	}

	/// <summary>Starts the daemon, optionally with a transcript on the selected session, and the app (optionally with the DevTools port).</summary>
	private async Task<Process> StartAsync(string? transcript, int? devToolsPort, params string[] dialogs)
	{
		_daemon = await CodexE2EDaemon.StartAsync(toolTurns: false);
		if (transcript != null)
			_daemon.Env.Base.WriteRaw(transcript);

		_app = new AppProcessHarness(_root, _daemon.WriteDiscovery(_root));
		var environment = devToolsPort is { } port ? CdpPage.EnvironmentFor(port) : new Dictionary<string, string>();
		var process = _app.Start(environment, dialogs.SelectMany(a => new[] { "--test-dialog", a }).ToArray());
		var started = await _app.WaitForLogAsync(process, StartTimeout, "Connected to daemon run", "Tree loaded:");
		Assert.True(started, "The app did not start against the test daemon. Log:\n" + _app.ReadLog());
		return process;
	}

	private async Task WaitForAsync(Func<bool> condition, string what)
	{
		var deadline = DateTime.UtcNow + StepTimeout;
		while (DateTime.UtcNow < deadline && !condition())
			await Task.Delay(100);

		Assert.True(condition(), $"Expected: {what}. Log:\n{_app.ReadLog()}");
	}

	private async Task OpenGeneralAsync(Process process)
	{
		Assert.True(await _clicker.ClickMainMenuItemAsync(process, "Settings…", StepTimeout), "The Settings entry of the main menu was not found. Log:\n" + _app.ReadLog());
		Assert.True(await _clicker.SelectTabAsync(process, "General tab", StepTimeout), "The General tab was not found. Log:\n" + _app.ReadLog());
		await WaitForAsync(() => _clicker.GetText(process, MaxAgeBox) != null, "the After a restart section shown");
	}

	private async Task CloseSettingsAsync(Process process)
	{
		Assert.True(await _clicker.ClickInAnyWindowAsync(process, "Close settings", StepTimeout), "Close could not be pressed. Log:\n" + _app.ReadLog());
		Assert.True(await _clicker.WaitForButtonGoneAsync(process, "Close settings", StepTimeout), "Settings did not close. Log:\n" + _app.ReadLog());
	}

	private static string Seed() =>
		EntryIdsEnv.EntryText("USER", 0, "typed on the desktop", "profile=\"work\"")
		+ EntryIdsEnv.EntryText("ASSISTANT", 1, "ok", "model=\"opus\" effort=\"high\"")
		+ EntryIdsEnv.EntryText("USER", 2, "[Resumed] Your previous turn was interrupted at 10:00 because the PC restarted. Continue where you left off.", "profile=\"work\" source=\"resumed\"")
		+ EntryIdsEnv.EntryText("ASSISTANT", 3, "continuing", "model=\"opus\" effort=\"high\"");

	/// <summary>
	/// TC.RCV.52, the label: a session whose transcript holds a resumed USER entry shows it teal with the label RESUMED (the desktop client's header labels are capitals, as SCHEDULED
	/// and SUPERVISOR are), and the user's own entry carries neither the label nor the teal.
	/// </summary>
	[Fact]
	public async Task TC_RCV_52_ResumedUserEntry_IsTealWithTheResumedLabel()
	{
		var port = CdpPage.FreePort();
		using var process = await StartAsync(Seed(), port);
		CdpPage? page = null;
		try
		{
			var ready = await _app.WaitForLogAsync(process, StartTimeout, $"Session {_daemon.Session.NodeId} opened", "click-to-first-paint");
			Assert.True(ready, "The app did not open the session. Log:\n" + _app.ReadLog());
			page = await CdpPage.ConnectAsync(port, "transcript.html", StartTimeout);

			var deadline = DateTime.UtcNow + StepTimeout;
			while (DateTime.UtcNow < deadline && (await page.EvalAsync("S && S.items ? S.items.length : 0"))?.GetValue<double>() < 4)
				await Task.Delay(100);

			// Every user entry the page rendered: [entry index, source, auto class, label, bubble background].
			var rows = (await page.EvalAsync(@"Array.from(document.querySelectorAll('.e.U')).map(e => { const it = S.items[parseInt(e.dataset.k, 10)];
				return [it.i, it.s, e.classList.contains('auto'), (e.querySelector('.h .lb') ? e.querySelector('.h .lb').textContent : ''), getComputedStyle(e.querySelector('.c')).backgroundColor]; })"))!.AsArray();

			var resumed = rows.Single(r => r![0]!.GetValue<int>() == 2)!;
			var mine = rows.Single(r => r![0]!.GetValue<int>() == 0)!;
			Assert.Equal("resumed", resumed[1]!.GetValue<string>());
			Assert.True(resumed[2]!.GetValue<bool>(), "the resumed entry has no auto (teal) class");
			Assert.Equal("RESUMED", resumed[3]!.GetValue<string>());
			Assert.False(mine[2]!.GetValue<bool>());
			Assert.Equal("", mine[3]!.GetValue<string>());
			Assert.NotEqual(mine[4]!.GetValue<string>(), resumed[4]!.GetValue<string>());
			var (r0, g0, b0) = Rgb(resumed[4]!.GetValue<string>());
			Assert.True(g0 > r0 && b0 > r0, $"the resumed background {resumed[4]} is not teal (green and blue above red)");
			Assert.DoesNotContain("[ERR]", _app.ReadLog());
		}
		finally
		{
			page?.Dispose();
			_app.Stop(process);
		}
	}

	private static (int R, int G, int B) Rgb(string css)
	{
		// "rgb(205, 238, 234)", or for a colour made by color-mix() "color(srgb 0.8 0.93 0.91)" (channels 0..1).
		var parts = css[(css.IndexOf('(') + 1)..css.IndexOf(')')].Split(new[] { ',', ' ', '/' }, StringSplitOptions.RemoveEmptyEntries).ToList();
		var scale = 1.0;
		if (parts[0] == "srgb")
		{
			parts.RemoveAt(0);
			scale = 255;
		}

		var c = parts.Take(3).Select(p => (int)Math.Round(double.Parse(p, System.Globalization.CultureInfo.InvariantCulture) * scale)).ToArray();
		return (c[0], c[1], c[2]);
	}

	/// <summary>
	/// TC.RCV.52, the settings: open Settings > General, find <c>Resume interrupted turns</c> and untick it, change <c>Maximum age of an interrupted turn (hours)</c> to 48, Save, reopen
	/// (the values are kept); close with an unsaved edit: the guard asks and names the section.
	/// </summary>
	[Fact]
	public async Task TC_RCV_52_SettingsGeneral_AfterARestart_UntickChangeSaveReopenAndTheCloseGuard()
	{
		// The one dialog of this test: the close guard of the last step is answered Discard.
		using var process = await StartAsync(null, null, "choice:discard");
		try
		{
			await OpenGeneralAsync(process);

			// The controls by their names, with the daemon's values (on, 24 hours, 1 attempt).
			Assert.True(_clicker.IsCheckBoxChecked(process, ResumeBox));
			Assert.Equal("24", _clicker.GetText(process, MaxAgeBox));
			Assert.Equal("1", _clicker.GetText(process, AttemptsBox));
			Assert.True(_daemon.Settings.Settings.ResumeInterruptedTurns);

			// Untick, 48 hours, Save: the daemon stores both.
			Assert.True(await _clicker.ToggleCheckBoxAsync(process, ResumeBox, StepTimeout), "The check box was not found. Log:\n" + _app.ReadLog());
			Assert.True(await _clicker.SetTextAsync(process, MaxAgeBox, "48", StepTimeout), "The age box was not found. Log:\n" + _app.ReadLog());
			Assert.True(await _clicker.ClickAsync(process, "Save settings", StepTimeout), "The Save button was not found. Log:\n" + _app.ReadLog());
			await WaitForAsync(() => !_daemon.Settings.Settings.ResumeInterruptedTurns && _daemon.Settings.Settings.ResumeMaxAgeHours == 48, "the edits stored by the daemon");
			Assert.Equal(1, _daemon.Settings.Settings.ResumeMaxAttempts);

			// Reopen: the values are kept.
			await CloseSettingsAsync(process);
			await OpenGeneralAsync(process);
			await WaitForAsync(() => !_clicker.IsCheckBoxChecked(process, ResumeBox) && _clicker.GetText(process, MaxAgeBox) == "48", "the saved values shown after reopening");

			// Close with an edit unsaved: the guard asks (answered Discard by the script) and names the section; nothing is stored.
			Assert.True(await _clicker.SetTextAsync(process, AttemptsBox, "3", StepTimeout), "The attempts box was not found. Log:\n" + _app.ReadLog());
			Assert.True(await _clicker.ClickInAnyWindowAsync(process, "Close settings", StepTimeout), "Close could not be pressed. Log:\n" + _app.ReadLog());
			Assert.True(await _app.WaitForLogAsync(process, StepTimeout, "answered with choice:discard"), "The unsaved-changes dialog was not asked. Log:\n" + _app.ReadLog());
			Assert.Contains("Unsaved changes in After a restart.", _app.ReadLog());
			Assert.True(await _clicker.WaitForButtonGoneAsync(process, "Close settings", StepTimeout), "Settings did not close. Log:\n" + _app.ReadLog());
			Assert.Equal(1, _daemon.Settings.Settings.ResumeMaxAttempts);

			var log = _app.ReadLog();
			Assert.DoesNotContain("[ERR]", log);
			Assert.DoesNotContain("[FTL]", log);
		}
		finally
		{
			_app.Stop(process);
		}
	}
}
