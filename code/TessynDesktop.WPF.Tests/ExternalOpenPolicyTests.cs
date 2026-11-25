using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.Tests.Fakes;

namespace TessynDesktop.WPF.Tests;

/// <summary>
/// The security rule of "Open in default app" (FR.26.10): every type may be handed to the default app except programs, scripts and shortcuts, which are shown in
/// their folder instead; a preview group with "OS default" on lifts the list for its own extensions.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ExternalOpenPolicyTests
{
	private readonly ExternalOpenPolicy _policy = new();

	[Theory]
	[InlineData("plan.md")]
	[InlineData("README.MARKDOWN")]
	[InlineData("notes.txt")]
	[InlineData("photo.PNG")]
	[InlineData("a.jpg")]
	[InlineData("a.jpeg")]
	[InlineData("a.gif")]
	[InlineData("a.webp")]
	[InlineData("clip.mp4")]
	[InlineData("clip.webm")]
	[InlineData("clip.mov")]
	[InlineData("doc.pdf")]
	[InlineData(@"C:\work\docs\report.pdf")]
	[InlineData("page.html")]
	[InlineData("page.HTM")]
	[InlineData("dir/with/slashes/readme.md")]
	[InlineData("song.mp3")]
	[InlineData("report.docx")]
	[InlineData("archive.zip")]
	[InlineData("drawing.svg")]
	[InlineData("Program.cs")]
	[InlineData("script.sh")]
	[InlineData("code.mjs")]
	public void EverythingThatIsNotOnTheDenyList_IsAllowed(string name) => Assert.True(_policy.IsAllowed(name));

	[Theory]
	[InlineData("setup.exe")]
	[InlineData("run.bat")]
	[InlineData("run.cmd")]
	[InlineData("script.ps1")]
	[InlineData("module.psm1")]
	[InlineData("shortcut.lnk")]
	[InlineData("link.url")]
	[InlineData("code.js")]
	[InlineData("code.vbs")]
	[InlineData("code.vbe")]
	[InlineData("code.wsf")]
	[InlineData("code.hta")]
	[InlineData("page.html.js")]
	[InlineData("installer.msi")]
	[InlineData("saver.scr")]
	[InlineData("old.com")]
	[InlineData("old.pif")]
	[InlineData("lib.dll")]
	[InlineData("tool.jar")]
	[InlineData("settings.reg")]
	[InlineData("applet.cpl")]
	[InlineData("code.jse")]
	[InlineData("code.wsh")]
	[InlineData("patch.msp")]
	[InlineData("patch.mst")]
	[InlineData("module.psd1")]
	[InlineData("pack.appx")]
	[InlineData("pack.appxbundle")]
	[InlineData("pack.msix")]
	[InlineData("pack.msixbundle")]
	[InlineData("deploy.application")]
	[InlineData("widget.gadget")]
	[InlineData("folder.library-ms")]
	[InlineData("page.settingcontent-ms")]
	[InlineData("cmd.scf")]
	[InlineData("setup.inf")]
	[InlineData("driver.sys")]
	[InlineData("control.ocx")]
	[InlineData("help.chm")]
	public void ProgramsScriptsAndShortcuts_AreShownInTheirFolder_NeverLaunched(string name)
	{
		Assert.False(_policy.IsAllowed(name));
		Assert.Equal(ExternalOpenDecision.ShowInFolder, _policy.Decide(name));
	}

	[Theory]
	[InlineData("noextension")]
	[InlineData(".md")]
	[InlineData("Makefile")]
	public void AFileWithoutAnExtension_IsShownInItsFolder(string name) => Assert.Equal(ExternalOpenDecision.ShowInFolder, _policy.Decide(name));

	[Theory]
	[InlineData("")]
	[InlineData(null)]
	public void NoName_IsRefused(string? name) => Assert.Equal(ExternalOpenDecision.Refused, _policy.Decide(name));

	[Theory]
	[InlineData("run.ps1")]
	[InlineData("setup.exe")]
	[InlineData("run.EXE.")]
	public void AnExtensionOfAnOsDefaultGroup_LiftsTheDenyList(string name)
	{
		Assert.Equal(ExternalOpenDecision.ShowInFolder, _policy.Decide(name));
		Assert.Equal(ExternalOpenDecision.Open, _policy.Decide(name, lifted: true));
	}

	[Theory]
	[InlineData("a.md\u0000.exe")]
	[InlineData("report.pdf:evil.exe")]
	[InlineData("annual\u202Efdp.png")]
	[InlineData("picture.pn\u0261")]
	public void TheLiftNeverRescuesAnUnacceptableName(string name) => Assert.Equal(ExternalOpenDecision.Refused, _policy.Decide(name, lifted: true));

	[Theory]
	[InlineData("run.exe.")]
	[InlineData("run.exe ")]
	[InlineData("run.exe. . ")]
	[InlineData("report.pdf:evil.exe")]
	[InlineData("report.pdf:$DATA")]
	[InlineData(@"C:\x\run.EXE")]
	[InlineData("a.md\u0000.exe")]
	[InlineData("a.pdf\n.exe")]
	public void TricksThatResolveToAnExecutable_AreRefused(string name) => Assert.False(_policy.IsAllowed(name));

	[Theory]
	[InlineData("annual\u202Efdp.png")]                 // right-to-left override: would display as annualgnp.pdf
	[InlineData("report\u200B.pdf")]                    // zero-width space
	[InlineData("report\u200D.pdf")]
	[InlineData("report\uFEFF.md")]                      // byte-order mark
	[InlineData("a\uE000b.png")]                         // private use
	[InlineData("a\uD83D\uDE00b.png")]                   // surrogate pair (emoji)
	[InlineData("notes.\u212Aarkdown")]                  // Kelvin sign: culture lowering would read it as ".markdown"
	[InlineData("notes.mar\u212Adown")]
	[InlineData("clip.mp\u0034\u00AD")]                  // soft hyphen (format)
	[InlineData("doc.p\u0064f\u202E")]
	[InlineData("picture.pn\u0261")]                     // non-ASCII extension look-alike
	public void SpoofingCharactersAndNonAsciiExtensions_AreRefused(string name)
	{
		Assert.False(_policy.IsAllowed(name));
		Assert.False(new ExternalOpenPolicy().IsAllowed(@"C:\x\" + name));
	}

	[Fact]
	public void TheDisplayName_ReplacesSpoofingCharacters_SoTheVisibleExtensionIsTheRealOne()
	{
		var shown = _policy.DisplayName("annual\u202Efdp.png");

		Assert.DoesNotContain('\u202E', shown);
		Assert.EndsWith("fdp.png", shown);
		Assert.Equal("plain.pdf", _policy.DisplayName("plain.pdf"));
	}

	[Theory]
	[InlineData("NUL.png")]
	[InlineData("COM1.pdf")]
	[InlineData("report~1.pdf")]       // 8.3 alias form: judged by its own extension only
	[InlineData("PROGRA~1.md")]
	public void ReservedAndShortNames_AreJudgedByTheirExtensionOnly_TheCacheNeverUsesThem(string name) =>
		Assert.True(_policy.IsAllowed(name));   // allowed to be opened; the cache file is always called "content" + the extension (see FilePreviewLoaderTests)

	[Theory]
	[InlineData("RUN~1.EXE")]
	[InlineData("SCRIPT~1.PS1")]
	[InlineData("INSTAL~1.MSI")]
	public void ShortAliasesOfExecutables_AreRefused(string name) => Assert.False(_policy.IsAllowed(name));

	[Fact]
	public void TheLauncherRefusesAFileReachedThroughAJunctionInsideTheCache()
	{
		using var temp = new TempAppPaths();
		var launcher = new SystemExternalFileLauncher(new ExternalOpenPolicy(), temp.Paths, NullLogger<SystemExternalFileLauncher>.Instance);
		var outside = Path.Combine(temp.Root, "outside");
		Directory.CreateDirectory(outside);
		File.WriteAllText(Path.Combine(outside, "content.pdf"), "%PDF-");
		Directory.CreateDirectory(temp.Paths.PreviewCacheDirectory);
		var junction = Path.Combine(temp.Paths.PreviewCacheDirectory, "abc");

		var made = new System.Diagnostics.Process { StartInfo = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true } };
		made.Start();
		made.StandardOutput.ReadToEnd();
		made.WaitForExit();
		Assert.True(Directory.Exists(junction), "the test could not create a junction");

		Assert.False(launcher.TryOpen(Path.Combine(junction, "content.pdf")));
	}

	[Fact]
	public void TheLeadingDirectoryNamesDoNotMatter_OnlyTheFileName()
	{
		Assert.False(_policy.IsAllowed(@"C:\docs.pdf\run.exe"));
		Assert.True(_policy.IsAllowed(@"C:\tools.exe\readme.md"));
	}

	[Fact]
	public void TheLauncherRefusesADisallowedTypeInsideTheCache_AndAnAllowedTypeOutsideIt()
	{
		using var temp = new TempAppPaths();
		var launcher = new SystemExternalFileLauncher(new ExternalOpenPolicy(), temp.Paths, NullLogger<SystemExternalFileLauncher>.Instance);
		Directory.CreateDirectory(temp.Paths.PreviewCacheDirectory);
		var inCache = Path.Combine(temp.Paths.PreviewCacheDirectory, "evil.bat");
		File.WriteAllText(inCache, "@echo off");
		var outside = Path.Combine(temp.Root, "outside.pdf");
		File.WriteAllText(outside, "%PDF-");

		Assert.False(launcher.TryOpen(inCache));
		Assert.False(launcher.TryOpen(outside));
		Assert.False(launcher.TryOpen(Path.Combine(temp.Paths.PreviewCacheDirectory, "..", "outside.pdf")));
		Assert.False(launcher.TryOpen(Path.Combine(temp.Paths.PreviewCacheDirectory, "missing.pdf")));
	}
}
