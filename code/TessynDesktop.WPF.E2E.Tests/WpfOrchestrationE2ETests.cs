using System.Diagnostics;
using TessynDesktop.Models;

namespace TessynDesktop.WPF.E2E.Tests;

/// <summary>
/// End to end for the reach grid in Settings > General (FR.16.16, UC.DOM.07, TC.DOM.42): the BUILT app against <see cref="CodexE2EDaemon"/>, whose <c>general</c>
/// settings section is the real one. The grid is driven through UI Automation by the names of its cells; what the daemon stored is read from its settings.
/// WPF E2E windows are never active, so the test waits on stored values and log lines, not on focus.
/// <b>Explicitly-run project:</b> run it only through <c>tools\e2e\Run-WpfE2E.ps1</c> (NR.6).
/// </summary>
/// <remarks>Created by Claude</remarks>
[Collection("wpf-app-e2e")]
public sealed class WpfOrchestrationE2ETests : IAsyncLifetime
{
	private const string ClaudeMayStartGpt = "Claude sessions may start GPT models";
	private const string ResetButton = "Reset orchestration reach";

	private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
	private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);

	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-wpf-orchestration-e2e-" + Guid.NewGuid().ToString("N"));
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

	private async Task<Process> StartAsync(params string[] dialogs)
	{
		_daemon = await CodexE2EDaemon.StartAsync(toolTurns: false);
		_app = new AppProcessHarness(_root, _daemon.WriteDiscovery(_root));
		var process = _app.Start(dialogs.SelectMany(a => new[] { "--test-dialog", a }).ToArray());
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
		await WaitForAsync(() => _clicker.Exists(process, ResetButton) || _clicker.IsCheckBoxEnabled(process, ClaudeMayStartGpt), "the Orchestration section shown");
	}

	private bool ClaudeRowHasGpt() =>
		_daemon.Settings.Settings.OrchestrationReach?.FirstOrDefault(r => r.Caller == ModelDomainKind.Claude)?.Targets.Contains(ReachTarget.Gpt) == true;

	/// <summary>
	/// TC.DOM.42: open Settings > General, find the grid, tick <c>Claude sessions may start GPT models</c> by its name, Save, reopen (the cell is checked), Reset, Save
	/// (the table is the default); close with an edit unsaved: the guard asks.
	/// </summary>
	[Fact]
	public async Task TC_DOM_42_SettingsGeneral_OrchestrationGrid_TickSaveReopenResetAndTheCloseGuard()
	{
		// The one dialog of this test: the close guard of the last step is answered Discard.
		using var process = await StartAsync("choice:discard");
		try
		{
			await OpenGeneralAsync(process);

			// The cells by their names: an editable cell, an always cell (checked, disabled) and an n/a cell (disabled).
			Assert.True(_clicker.IsCheckBoxEnabled(process, ClaudeMayStartGpt));
			Assert.False(_clicker.IsCheckBoxChecked(process, ClaudeMayStartGpt));
			Assert.True(_clicker.IsCheckBoxChecked(process, "Claude sessions may start Claude models"));
			Assert.False(_clicker.IsCheckBoxEnabled(process, "Claude sessions may start Claude models"));
			Assert.True(_clicker.IsCheckBoxChecked(process, "GPT sessions may start Local models"));
			Assert.Null(_daemon.Settings.Settings.OrchestrationReach);

			// Tick, Save: the daemon stores the normalised table.
			Assert.True(await _clicker.ToggleCheckBoxAsync(process, ClaudeMayStartGpt, StepTimeout), "The cell was not found. Log:\n" + _app.ReadLog());
			Assert.True(await _clicker.ClickAsync(process, "Save settings", StepTimeout), "The Save button was not found. Log:\n" + _app.ReadLog());
			await WaitForAsync(ClaudeRowHasGpt, "the ticked cell stored by the daemon");
			Assert.Equal(4, _daemon.Settings.Settings.OrchestrationReach!.Count);

			// Reopen: the cell is checked.
			Assert.True(await _clicker.ClickInAnyWindowAsync(process, "Close settings", StepTimeout), "Close could not be pressed. Log:\n" + _app.ReadLog());
			Assert.True(await _clicker.WaitForButtonGoneAsync(process, "Close settings", StepTimeout), "Settings did not close. Log:\n" + _app.ReadLog());
			await OpenGeneralAsync(process);
			await WaitForAsync(() => _clicker.IsCheckBoxChecked(process, ClaudeMayStartGpt), "the saved cell checked after reopening");

			// Reset, Save: the stored table is dropped (the defaults) and the cell is unchecked again.
			Assert.True(await _clicker.ClickAsync(process, ResetButton, StepTimeout), "The Reset button was not found. Log:\n" + _app.ReadLog());
			Assert.False(_clicker.IsCheckBoxChecked(process, ClaudeMayStartGpt));
			Assert.True(await _clicker.ClickAsync(process, "Save settings", StepTimeout));
			await WaitForAsync(() => _daemon.Settings.Settings.OrchestrationReach == null, "the stored table dropped (the defaults)");
			await WaitForAsync(() => !_clicker.IsCheckBoxChecked(process, ClaudeMayStartGpt), "the cell unchecked after the reset was saved");

			// Close with an edit unsaved: the guard asks (answered Discard by the script), nothing is stored.
			Assert.True(await _clicker.ToggleCheckBoxAsync(process, ClaudeMayStartGpt, StepTimeout));
			Assert.True(await _clicker.ClickInAnyWindowAsync(process, "Close settings", StepTimeout), "Close could not be pressed. Log:\n" + _app.ReadLog());
			Assert.True(await _app.WaitForLogAsync(process, StepTimeout, "answered with choice:discard"), "The unsaved-changes dialog was not asked. Log:\n" + _app.ReadLog());
			Assert.True(await _clicker.WaitForButtonGoneAsync(process, "Close settings", StepTimeout), "Settings did not close. Log:\n" + _app.ReadLog());
			Assert.Null(_daemon.Settings.Settings.OrchestrationReach);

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
