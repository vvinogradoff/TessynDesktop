using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.Rendering;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.State;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels;
using TessynDesktop.WPF.ViewModels.Settings;
using TessynDesktop.WPF.Views;

namespace TessynDesktop.WPF.Tests;

/// <summary>
/// FR.26.10 (TC.LK.68 to TC.LK.81): the original file opens in the OS default app, a program or script only shows its folder, a group with "OS default" never
/// previews, an unknown type goes to the OS, and the gestures of the transcript, the Focus card text and the Focus file references are one set.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class OpenInDefaultAppTests : IDisposable
{
	private const string Mp3 = @"C:\music\song.mp3";
	private const string Notes = @"C:\work\notes.md";
	private const string Script = @"C:\work\run.ps1";

	private readonly FakeTessynClient _client = new();
	private readonly FakeTranscriptSurface _surface = new();
	private readonly FakeUrlLauncher _urls = new();
	private readonly FakeExternalFileLauncher _cacheLauncher = new();
	private readonly FakeOriginalFileLauncher _original = new();
	private readonly RecordingPreviewRouter _router = new();
	private readonly TempAppPaths _temp = new();
	private readonly SessionPaneViewModel _pane;

	public OpenInDefaultAppTests()
	{
		var ui = new ImmediateUiDispatcher();
		var policy = new ExternalOpenPolicy();
		var store = new PreviewFileStore(_temp.Paths);
		var preview = new FilePreviewViewModel(
			new FilePreviewLoader(_client, new FileKindClassifier(), store, policy), new FakePreviewSurface(), new MarkdigEntryRenderer(new UrlPolicy()), _cacheLauncher,
			policy, store, _urls, ui, NullLogger<FilePreviewViewModel>.Instance, original: _original);
		_pane = new SessionPaneViewModel(
			_client, _surface, new MarkdigEntryRenderer(new UrlPolicy()), _urls, ui, new SwitchLatencyTracker(NullLogger<SwitchLatencyTracker>.Instance),
			NullLogger<SessionPaneViewModel>.Instance, Constants.Limits.MaxCachedTranscripts,
			new FocusViewModel(_client, ui, NullLogger<FocusViewModel>.Instance), preview, new MediaPreviewPolicy(), originalLauncher: _original)
		{
			PreviewRouter = _router,
		};
	}

	public void Dispose()
	{
		_pane.Dispose();
		_temp.Dispose();
	}

	/// <summary>A session whose entry 3 names <paramref name="path"/>; the daemon serves it as <paramref name="name"/> and reports <paramref name="absolute"/> as the original.</summary>
	private async Task OpenWithPathAsync(string path, string name, string mime, string? absolute, string content = "payload")
	{
		var session = FakeSession.WithEntries(10, "Session a");
		session.Entries = [.. session.Entries.Select(e => e with { EntryId = $"fa:{e.Index}", Content = $"entry {e.Index}" })];
		session.Entries[3] = session.Entries[3] with { Content = $"see {path} now" };
		_client.Sessions["a"] = session;
		_client.Files["h1"] = (name, mime, Encoding.UTF8.GetBytes(content));
		_client.PreviewHandles[$"a|fa:3|{path}"] = "h1";
		if (absolute != null)
			_client.PreviewAbsolutePaths["h1"] = absolute;

		await _pane.OpenAsync("a");
	}

	// ---- transcript path: Ctrl+click and Ctrl+Shift+click (TC.LK.77, TC.LK.78) ----

	[Fact]
	public async Task CtrlClickOnAFileTheClientCannotPreview_OpensTheOriginalInTheOs_NoPaneNoRouter()
	{
		await OpenWithPathAsync(Mp3, "song.mp3", "application/octet-stream", Mp3);

		_surface.RaisePathClicked(3, Mp3);

		Assert.Equal([Mp3], _original.Requested);
		Assert.Empty(_router.Files);
		Assert.False(_pane.Preview!.IsOpen);
		Assert.Null(_pane.Notice);
		Assert.NotEqual(Constants.Texts.PreviewUnsupported, _pane.Preview.Error);
	}

	[Fact]
	public async Task CtrlClickOnAPreviewableFile_StillPreviews_AndTheOriginalIsNotOpened()
	{
		_router.TakesFiles = true;
		await OpenWithPathAsync(Notes, "notes.md", "text/markdown", Notes);

		_surface.RaisePathClicked(3, Notes);

		Assert.Single(_router.Files);
		Assert.Equal(Notes, _router.Files[0].Target.OriginalPath);   // the pane's "Open in default app" opens the original
		Assert.Empty(_original.Requested);
	}

	[Fact]
	public async Task CtrlShiftClickOnAPreviewableFile_OpensTheOriginalInsteadOfThePreview()
	{
		_router.TakesFiles = true;
		await OpenWithPathAsync(Notes, "notes.md", "text/markdown", Notes);

		_surface.RaisePathExternalRequested(3, Notes);

		Assert.Equal([Notes], _original.Requested);
		Assert.Empty(_router.Files);
		Assert.False(_pane.Preview!.IsOpen);
	}

	[Fact]
	public async Task AFileOfAGroupWithOsDefault_NeverOpensAPreview_ItGoesToTheOs()
	{
		_router.TakesFiles = true;
		_router.OsDefaultExtensions.Add(".md");
		await OpenWithPathAsync(Notes, "notes.md", "text/markdown", Notes);

		_surface.RaisePathClicked(3, Notes);

		Assert.Equal([Notes], _original.Requested);
		Assert.Empty(_router.Files);
	}

	[Fact]
	public async Task CtrlClickOnAFileOfAGroupWithoutOsDefault_StillPreviews()
	{
		_router.TakesFiles = true;   // the group takes it for a preview; OpensInOsDefault is false for it
		await OpenWithPathAsync(Script, "run.ps1", "text/plain", Script);

		_surface.RaisePathClicked(3, Script);

		Assert.Single(_router.Files);
		Assert.Empty(_original.Requested);
	}

	[Fact]
	public async Task AProgramOrScript_ShowsItsFolder_AndSaysSo()
	{
		_original.Result = OriginalOpenResult.ShownInFolder;
		await OpenWithPathAsync(Script, "run.ps1", "text/plain", Script);

		_surface.RaisePathExternalRequested(3, Script);

		Assert.Equal([Script], _original.Requested);
		Assert.Equal(Constants.Texts.OpenedFolderNote, _pane.Notice);
	}

	// ---- the original cannot be reached: the cache copy (TC.LK.74) ----

	[Fact]
	public async Task AnUnreachableOriginal_FallsBackToTheCacheCopy()
	{
		_original.Result = OriginalOpenResult.Unreachable;
		await OpenWithPathAsync(Mp3, "song.mp3", "application/octet-stream", Mp3, content: "ID3 audio");

		_surface.RaisePathClicked(3, Mp3);
		await Task.Delay(50);

		var opened = Assert.Single(_cacheLauncher.Opened);
		Assert.EndsWith("content.mp3", opened);
		Assert.StartsWith(_temp.Paths.PreviewCacheDirectory, opened, StringComparison.OrdinalIgnoreCase);
		Assert.Null(_pane.Notice);
	}

	[Fact]
	public async Task WithoutAnAbsolutePath_LikeTheRelay_TheCacheCopyOpens_AndTheOriginalLauncherIsNotAsked()
	{
		await OpenWithPathAsync(Mp3, "song.mp3", "application/octet-stream", absolute: null, content: "ID3 audio");

		_surface.RaisePathExternalRequested(3, Mp3);
		await Task.Delay(50);

		Assert.Empty(_original.Requested);
		Assert.Single(_cacheLauncher.Opened);
	}

	[Fact]
	public async Task AScriptWithNoReachableOriginal_IsNeverLaunchedFromTheCache()
	{
		_original.Result = OriginalOpenResult.Unreachable;
		await OpenWithPathAsync(Script, "run.ps1", "text/plain", Script);

		_surface.RaisePathExternalRequested(3, Script);

		Assert.Empty(_cacheLauncher.Opened);
		Assert.Equal(Constants.Texts.NotStartedNote, _pane.Notice);
		Assert.DoesNotContain(_client.Calls, c => c.StartsWith("file.read", StringComparison.Ordinal));
	}

	[Theory]
	[InlineData(OriginalOpenResult.Refused)]
	[InlineData(OriginalOpenResult.Failed)]
	public async Task ARefusedOrFailedLaunch_SaysSo_AndDoesNotFallBack(OriginalOpenResult result)
	{
		_original.Result = result;
		await OpenWithPathAsync(Mp3, "song.mp3", "application/octet-stream", Mp3);

		_surface.RaisePathExternalRequested(3, Mp3);

		Assert.Equal(Constants.Texts.OpenInDefaultAppFailed, _pane.Notice);
		Assert.Empty(_cacheLauncher.Opened);
	}

	// ---- Focus: card text paths and file references (TC.LK.80) ----

	private async Task OpenWithFocusItemAsync(string body, params AttentionRefDto[] refs)
	{
		_client.Sessions["a"] = FakeSession.WithEntries(3, "Session a");
		_client.Attention["a"] =
		[
			new AttentionItemDto { Id = "A1", Number = 1, Kind = AttentionKind.Ask, Status = AttentionStatus.Open, Title = "Which?", Body = body, CreatedUtc = DateTimeOffset.UnixEpoch, Refs = refs },
		];
		await _pane.OpenAsync("a");
		await _pane.Focus.WhenIdleAsync();
	}

	[Fact]
	public async Task AFocusCardPath_CtrlShift_OpensTheOriginal_CtrlPreviews()
	{
		_router.TakesFiles = true;
		await OpenWithFocusItemAsync($"The report is {Notes} now");
		_client.Files["h1"] = ("notes.md", "text/markdown", Encoding.UTF8.GetBytes("# x"));
		_client.PreviewHandles[$"a|A1|{Notes}"] = "h1";
		_client.PreviewAbsolutePaths["h1"] = Notes;

		await _pane.PreviewFocusPathAsync(new FocusPathRequest("a", "A1", Notes, false));
		Assert.Single(_router.Files);
		Assert.Empty(_original.Requested);

		await _pane.PreviewFocusPathAsync(new FocusPathRequest("a", "A1", Notes, false, External: true));
		Assert.Equal([Notes], _original.Requested);
		Assert.Single(_router.Files);   // no second preview
	}

	[Fact]
	public async Task AFocusFileReference_OpenInDefaultApp_UsesItsAbsolutePath()
	{
		var reference = new AttentionRefDto { Kind = "file", RefId = "r1", Name = "plan.md", Mime = "text/markdown", AbsolutePath = Notes };
		await OpenWithFocusItemAsync("body", reference);
		_router.TakesFiles = true;
		var refVm = _pane.Focus.Items.Single().Refs.Single();

		await _pane.ActivateRefAsync(refVm.Reference);
		Assert.Single(_router.Files);
		Assert.Equal(Notes, _router.Files[0].Target.OriginalPath);
		Assert.Empty(_original.Requested);

		Assert.True(refVm.OpenInDefaultAppCommand.CanExecute(null));
		refVm.OpenInDefaultAppCommand.Execute(null);
		await Task.Delay(50);

		Assert.Equal([Notes], _original.Requested);
		Assert.Single(_router.Files);
	}

	[Fact]
	public async Task AFocusFileReferenceOfAnUnknownType_GoesToTheOs_OnAPlainClick()
	{
		var reference = new AttentionRefDto { Kind = "file", RefId = "r2", Name = "song.mp3", Mime = "application/octet-stream", AbsolutePath = Mp3 };
		await OpenWithFocusItemAsync("body", reference);
		_router.TakesFiles = true;

		await _pane.ActivateRefAsync(reference);

		Assert.Equal([Mp3], _original.Requested);
		Assert.Empty(_router.Files);
	}

	[Fact]
	public async Task OnlyAFileReference_HasTheDefaultAppEntry()
	{
		await OpenWithFocusItemAsync(
			"body",
			new AttentionRefDto { Kind = "file", RefId = "r1", Name = "a.md" },
			new AttentionRefDto { Kind = "url", Url = "https://example.com/x" },
			new AttentionRefDto { Kind = "entry", NodeId = "a", EntryId = "fa:1" });

		var refs = _pane.Focus.Items.Single().Refs.ToList();

		Assert.Equal([true, false, false], refs.Select(r => r.OpenInDefaultAppCommand.CanExecute(null)));
		Assert.Equal([true, true, false], refs.Select(r => r.HasMenu));
		Assert.Contains(Constants.OpenDefault.CtrlShiftClickLine, refs[0].ToolTip);
	}

	[Theory]
	[InlineData(System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift, true)]
	[InlineData(System.Windows.Input.ModifierKeys.Control, false)]
	[InlineData(System.Windows.Input.ModifierKeys.Shift, false)]
	[InlineData(System.Windows.Input.ModifierKeys.None, false)]
	[InlineData(System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift | System.Windows.Input.ModifierKeys.Alt, false)]
	public void TheDefaultAppGesture_IsExactlyCtrlShift(System.Windows.Input.ModifierKeys modifiers, bool expected) =>
		Assert.Equal(expected, new OpenDefaultGesture().Matches(modifiers));
}

/// <summary>FR.26.10 (TC.LK.73): the checks before an original leaves Tessyn, over real temp files and a recording shell.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class SystemOriginalFileLauncherTests : IDisposable
{
	private sealed class RecordingStarter : IShellStarter
	{
		public List<string> Opened { get; } = [];

		public List<string> Folders { get; } = [];

		public bool Succeeds { get; set; } = true;

		public bool OpenFile(string fullPath)
		{
			Opened.Add(fullPath);
			return Succeeds;
		}

		public bool ShowInFolder(string fullPath)
		{
			Folders.Add(fullPath);
			return Succeeds;
		}
	}

	private readonly TempAppPaths _temp = new();
	private readonly RecordingStarter _starter = new();

	public void Dispose() => _temp.Dispose();

	private SystemOriginalFileLauncher Launcher(params PreviewGroupModel[] groups) =>
		new(new ExternalOpenPolicy(), _starter, new FakePreviewSettingsService(groups), new PreviewGroupMatcher(), NullLogger<SystemOriginalFileLauncher>.Instance);

	private string MakeFile(string relative, string content = "x")
	{
		var full = Path.Combine(_temp.Root, relative);
		Directory.CreateDirectory(Path.GetDirectoryName(full)!);
		File.WriteAllText(full, content);
		return full;
	}

	[Theory]
	[InlineData("song.mp3")]
	[InlineData("report.docx")]
	[InlineData("archive.zip")]
	[InlineData("notes.md")]
	public void AnyTypeOffTheDenyList_OpensTheOriginal_ByTheShell(string name)
	{
		var file = MakeFile("docs\\" + name);

		Assert.Equal(OriginalOpenResult.Opened, Launcher().TryOpenOriginal(file));

		Assert.Equal([file], _starter.Opened);
		Assert.Empty(_starter.Folders);
	}

	[Theory]
	[InlineData("run.ps1")]
	[InlineData("setup.EXE")]
	[InlineData("tool.lnk")]
	[InlineData("a.hta")]
	public void AProgramScriptOrShortcut_ShowsItsFolder_AndIsNeverStarted(string name)
	{
		var file = MakeFile(name);

		Assert.Equal(OriginalOpenResult.ShownInFolder, Launcher().TryOpenOriginal(file));

		Assert.Equal([file], _starter.Folders);
		Assert.Empty(_starter.Opened);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void AnExtensionListedInAGroup_LiftsTheDenyList_ForThatExtensionOnly_WhateverTheOsDefaultOption(bool osDefault)
	{
		var script = MakeFile("run.ps1");
		var program = MakeFile("setup.exe");
		var group = new PreviewGroupModel { Id = "g", Name = "Scripts", Patterns = "ps1", OsDefault = osDefault };

		Assert.Equal(OriginalOpenResult.Opened, Launcher(group).TryOpenOriginal(script));
		Assert.Equal(OriginalOpenResult.ShownInFolder, Launcher(group).TryOpenOriginal(program));
		Assert.Equal([script], _starter.Opened);
		Assert.Equal([program], _starter.Folders);
	}

	[Fact]
	public void WithoutAGroupForTheExtension_TheDenyListHolds()
	{
		var script = MakeFile("run.ps1");

		Assert.Equal(OriginalOpenResult.ShownInFolder, Launcher(new PreviewGroupModel { Id = "g", Name = "Docs", Patterns = "md" }).TryOpenOriginal(script));
		Assert.Empty(_starter.Opened);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("docs\\notes.md")]                       // relative
	[InlineData("\\\\server\\share\\notes.md")]          // UNC
	[InlineData("//server/share/notes.md")]
	[InlineData("\\\\?\\C:\\Windows\\notes.md")]         // device path
	[InlineData("\\\\.\\C:\\Windows\\notes.md")]
	[InlineData("\\work\\notes.md")]                    // rooted without a drive
	public void APathThatIsNotALocalAbsoluteOne_IsUnreachable_NothingStarts(string? path)
	{
		Assert.Equal(OriginalOpenResult.Unreachable, Launcher().TryOpenOriginal(path));

		Assert.Empty(_starter.Opened);
		Assert.Empty(_starter.Folders);
	}

	[Fact]
	public void AnAlternateDataStream_IsNeverOpened()
	{
		var file = MakeFile("notes.md");

		// In the name: the policy refuses; in a folder segment: the path check does.
		Assert.Equal(OriginalOpenResult.Refused, Launcher().TryOpenOriginal(file + ":secret"));
		Assert.Equal(OriginalOpenResult.Unreachable, Launcher().TryOpenOriginal(Path.Combine(_temp.Root, "docs:evil", "notes.md")));
		Assert.Empty(_starter.Opened);
	}

	[Fact]
	public void AMissingFile_IsUnreachable_SoTheCallerCanUseTheCacheCopy()
	{
		Assert.Equal(OriginalOpenResult.Unreachable, Launcher().TryOpenOriginal(Path.Combine(_temp.Root, "gone.mp3")));
		Assert.Equal(OriginalOpenResult.Unreachable, Launcher().TryOpenOriginal(Path.Combine(_temp.Root, "gone.ps1")));   // a missing script shows nothing either
		Assert.Empty(_starter.Opened);
		Assert.Empty(_starter.Folders);
	}

	[Fact]
	public void AFolder_IsNotAFile()
	{
		Directory.CreateDirectory(Path.Combine(_temp.Root, "music.mp3"));

		Assert.Equal(OriginalOpenResult.Unreachable, Launcher().TryOpenOriginal(Path.Combine(_temp.Root, "music.mp3")));
	}

	[Fact]
	public void AFileReachedThroughAJunction_IsUnreachable()
	{
		var outside = Path.Combine(_temp.Root, "outside");
		Directory.CreateDirectory(outside);
		File.WriteAllText(Path.Combine(outside, "song.mp3"), "x");
		var junction = Path.Combine(_temp.Root, "link");

		var made = new System.Diagnostics.Process { StartInfo = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true } };
		made.Start();
		made.StandardOutput.ReadToEnd();
		made.WaitForExit();
		Assert.True(Directory.Exists(junction), "the test could not create a junction");

		Assert.Equal(OriginalOpenResult.Unreachable, Launcher().TryOpenOriginal(Path.Combine(junction, "song.mp3")));
		Assert.Empty(_starter.Opened);
	}

	[Theory]
	[InlineData("a.md\u0000.exe")]
	[InlineData("annual\u202Efdp.png")]
	[InlineData("picture.pn\u0261")]
	[InlineData("C:notes.md")]   // drive-relative: the colon cannot be part of a file name
	public void AnUnacceptableName_IsRefused(string name) =>
		Assert.Equal(OriginalOpenResult.Refused, Launcher().TryOpenOriginal(Path.Combine(_temp.Root, name)));

	[Fact]
	public void AShellThatFails_ReportsFailed()
	{
		var file = MakeFile("song.mp3");
		_starter.Succeeds = false;

		Assert.Equal(OriginalOpenResult.Failed, Launcher().TryOpenOriginal(file));
	}
}

/// <summary>FR.26.10 (TC.LK.75, TC.LK.76): the OS default option of a preview group and how the router honours it.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class OsDefaultGroupTests : IDisposable
{
	private readonly ClientSettingsStore _store = SettingsTestSupport.NewStore();
	private readonly PreviewSettingsService _settings;
	private readonly PreviewRouter _router;

	public OsDefaultGroupTests()
	{
		_settings = new PreviewSettingsService(_store);
		_router = new PreviewRouter(_settings, new PreviewGroupMatcher(), new FakeMonitorWatcher(2), new FakePreviewWindowFactory(), new UrlPolicy(), new ImmediateUiDispatcher(), NullLogger<PreviewRouter>.Instance);
	}

	public void Dispose() => _router.Dispose();

	private void Save(params PreviewGroupModel[] groups) => _settings.SaveGroups(groups);

	[Fact]
	public void TheOptionIsOffByDefault_AndForTheDefaultGroups()
	{
		Assert.False(new PreviewGroupModel().OsDefault);
		Assert.All(_settings.Groups, g => Assert.False(g.OsDefault));
	}

	[Fact]
	public void TheOptionIsStoredWithTheGroup()
	{
		Save(new PreviewGroupModel { Id = "docs", Name = "Docs", Patterns = "docx xlsx", OsDefault = true }, new PreviewGroupModel { Id = "md", Name = "Md", Patterns = "md" });

		Assert.Equal([true, false], new PreviewSettingsService(_store).Groups.Select(g => g.OsDefault));
	}

	[Fact]
	public void AnOlderSettingsFileWithoutTheOption_LoadsWithItOff()
	{
		var json = """{"Id":"old","Name":"Old","Patterns":"md","AutoClose":true}""";

		var group = System.Text.Json.JsonSerializer.Deserialize<PreviewGroupModel>(json)!;

		Assert.False(group.OsDefault);
		Assert.True(group.AutoClose);
	}

	[Fact]
	public void TheSettingsRow_ShowsStoresAndEditsTheOption()
	{
		Save(new PreviewGroupModel { Id = "docs", Name = "Docs", Patterns = "docx", OsDefault = true });
		var section = new PreviewsSectionViewModel(_settings, new PreviewGroupMatcher(), new NoCleaner(), new NoDialogs(), new ImmediateUiDispatcher());
		var row = section.Groups.Single();

		Assert.True(row.OsDefault);
		Assert.False(section.HasChanges);
		row.OsDefault = false;
		Assert.True(section.HasChanges);
		Assert.False(row.ToModel().OsDefault);
		section.SaveAsync().GetAwaiter().GetResult();
		Assert.False(_settings.Groups.Single().OsDefault);
		Assert.Contains("OS default", row.OsDefaultAutomationName);
	}

	[Fact]
	public void AFileOfAnOsDefaultGroup_IsNeverRouted_InAnyMode()
	{
		Save(new PreviewGroupModel { Id = "docs", Name = "Docs", Patterns = "docx md", OsDefault = true }, new PreviewGroupModel { Id = "img", Name = "Img", Patterns = "png" });
		var client = new FakeTessynClient();

		Assert.True(_router.OpensInOsDefault("report.DOCX"));
		Assert.True(_router.OpensInOsDefault(@"C:\x\notes.md"));
		Assert.False(_router.OpensInOsDefault("a.png"));
		Assert.False(_router.OpensInOsDefault("a.txt"));
		Assert.False(_router.OpensInOsDefault(null));
		Assert.False(_router.WouldRouteFile("notes.md"));
		Assert.False(_router.TryOpenFile(new PreviewItemModel { Kind = PreviewItemKind.File, FileName = "notes.md" }, new PreviewTarget("h", "notes.md"), client));
		Assert.True(_router.WouldRouteFile("a.png"));   // a group without the option still routes
	}

	[Fact]
	public void AnAddressPatternIgnoresTheOption()
	{
		Save(new PreviewGroupModel { Id = "web", Name = "Web", Patterns = "https://example.com/*", OsDefault = true });

		Assert.False(_router.OpensInOsDefault("page.html"));
	}

	private sealed class NoCleaner : IBrowserDataCleaner
	{
		public Task<bool> ClearAsync() => Task.FromResult(true);
	}

	private sealed class NoDialogs : IDialogService
	{
		public void CancelPending()
		{
		}

		public Task<bool> ConfirmAsync(ConfirmDialogRequest request) => Task.FromResult(true);

		public Task<string?> InputAsync(InputDialogRequest request) => Task.FromResult<string?>(null);

		public Task<string?> ChoiceAsync(ChoiceDialogRequest request) => Task.FromResult<string?>(null);
	}
}
