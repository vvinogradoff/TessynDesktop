using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>
/// FR.26.10 (TC.LK.68 to TC.LK.70): the local desktop client may preview and read any type and learns the resolved path of the original; the relay keeps its
/// allow-list and never gets a server path, neither from <c>file.preview</c> nor from the references of <c>attention.list</c>.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class OpenOriginalFileTests : IDisposable
{
	private readonly FocusRefsEnv _env = new();

	public void Dispose() => _env.Dispose();

	private string PreviewParams(string itemId, string path) => new JsonObject { ["nodeId"] = _env.Session.NodeId, ["itemId"] = itemId, ["path"] = path }.ToJsonString();

	private async Task<string> PostAsync(string title, string body)
	{
		await _env.PostAsync(new JsonObject { ["kind"] = "ask", ["title"] = title, ["body"] = body });
		return _env.Attention.GetItems(_env.Session.NodeId).Single(i => i.Title == title).Id;
	}

	[Theory]
	[InlineData("song.mp3")]
	[InlineData("report.docx")]
	[InlineData("archive.zip")]
	[InlineData("run.ps1")]
	[InlineData("noextension")]
	public async Task TC_LK_68_Loopback_previews_and_reads_any_type_and_reports_the_resolved_path(string name)
	{
		var full = _env.WriteFile(name, new byte[] { 1, 2, 3, 4 });
		var id = await PostAsync("Open " + name, $"the file is {full}");

		var preview = await _env.ResultAsync("file.preview", PreviewParams(id, full), TdcpTransport.Loopback);
		var read = await _env.ResultAsync("file.read", new JsonObject { ["handle"] = preview["handle"]!.GetValue<string>() }.ToJsonString(), TdcpTransport.Loopback);

		Assert.Equal(full, preview["absolutePath"]!.GetValue<string>());
		Assert.Equal(name, preview["name"]!.GetValue<string>());
		if (name != "run.ps1")   // a script is a text type: its bytes are read as utf8, not base64
			Assert.Equal("AQIDBA==", read["data"]!.GetValue<string>());
	}

	[Fact]
	public async Task TC_LK_68_A_relative_path_resolves_inside_the_working_directory_and_is_reported_in_full()
	{
		var full = _env.WriteFile("sub/song.mp3", new byte[] { 9 });
		var id = await PostAsync("Relative", "the file is sub/song.mp3");

		var preview = await _env.ResultAsync("file.preview", PreviewParams(id, "sub/song.mp3"), TdcpTransport.Loopback);

		Assert.Equal(full, preview["absolutePath"]!.GetValue<string>(), ignoreCase: true);
	}

	[Fact]
	public async Task TC_LK_68_The_provenance_rules_still_apply_on_loopback()
	{
		var full = _env.WriteFile("song.mp3", new byte[] { 1 });
		var other = _env.WriteFile("other.mp3", new byte[] { 1 });
		var missing = full.Replace("song.mp3", "gone.mp3");
		var id = await PostAsync("Open", $"the file is {full} and {missing}");

		Assert.Contains("does not occur", await _env.ErrorAsync("file.preview", PreviewParams(id, other), TdcpTransport.Loopback));
		Assert.Contains("File not found", await _env.ErrorAsync("file.preview", PreviewParams(id, missing), TdcpTransport.Loopback));
	}

	[Theory]
	[InlineData("song.mp3")]
	[InlineData("scan.tif")]
	[InlineData("scan.tiff")]
	public async Task TC_LK_69_The_relay_keeps_its_allow_list_for_those_types(string name)
	{
		var full = _env.WriteFile(name, new byte[] { 1, 2, 3, 4 });
		var id = await PostAsync("Open " + name, $"the file is {full}");

		var denied = await _env.ErrorAsync("file.preview", PreviewParams(id, full), TdcpTransport.Relay);

		Assert.Contains("allowlist", denied);
	}

	[Fact]
	public async Task TC_LK_69_The_relay_preview_of_an_allowed_file_never_carries_a_path_and_loopback_does()
	{
		var full = _env.WriteFile("notes.md", "# hi");
		var id = await PostAsync("Open notes", $"the file is {full}");

		var loopback = await _env.ResultAsync("file.preview", PreviewParams(id, full), TdcpTransport.Loopback);
		var relay = await _env.ResultAsync("file.preview", PreviewParams(id, full), TdcpTransport.Relay);

		Assert.Equal(full, loopback["absolutePath"]!.GetValue<string>());
		Assert.Null(relay["absolutePath"]);
		Assert.DoesNotContain(full, relay.ToJsonString(), StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("absolutePath", relay.ToJsonString(), StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public async Task TC_LK_70_Tiff_is_typed_as_an_image_for_loopback()
	{
		var full = _env.WriteFile("scan.tif", new byte[] { 1, 2 });
		var id = await PostAsync("Open scan", $"the file is {full}");

		var preview = await _env.ResultAsync("file.preview", PreviewParams(id, full), TdcpTransport.Loopback);

		Assert.Equal("image/tiff", preview["mime"]!.GetValue<string>());
		Assert.Equal((FileTypeClass.Image, "image/tiff"), FileAccessPolicy.Classify("scan.TIFF"));
	}

	[Fact]
	public async Task TC_LK_69_A_file_reference_carries_its_path_over_loopback_and_never_over_the_relay()
	{
		var full = _env.WriteFile("song.mp3", new byte[] { 1, 2 });
		await _env.PostAsync(FocusRefsEnv.ItemWithRefs("Song", FocusRefsEnv.FileRef("song.mp3")));

		var loopback = (await _env.ResultAsync("attention.list", _env.Base.NodeParams(), TdcpTransport.Loopback))["items"]![0]!["refs"]![0]!;
		var relay = (await _env.ResultAsync("attention.list", _env.Base.NodeParams(), TdcpTransport.Relay))["items"]![0]!["refs"]![0]!;

		Assert.Equal(full, loopback["absolutePath"]!.GetValue<string>(), ignoreCase: true);
		Assert.Null(relay["absolutePath"]);
		Assert.DoesNotContain("absolutePath", relay.ToJsonString(), StringComparison.OrdinalIgnoreCase);
	}
}
