using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>TC.AM.77 (FR.34.26): <c>api-keys.dat</c> is a denied path for <c>file.read</c> and <c>file.preview</c> on every transport.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiKeysFileAccessTests : IDisposable
{
	private readonly FocusRefsEnv _env = new();

	public void Dispose() => _env.Dispose();

	private string KeyFile()
	{
		var path = Path.Combine(_env.DataRoot, Constants.ApiModels.KeyFileName);
		File.WriteAllText(path, "not really a key store");
		return path;
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void TC_AM_77_ThePolicy_DeniesTheKeyFile_OnBothTransports(bool relay)
	{
		Assert.True(FileAccessPolicy.IsDenied(Path.Combine(_env.DataRoot, Constants.ApiModels.KeyFileName), _env.DataRoot, relay));
	}

	[Fact]
	public void TC_AM_77_ARefCannotPointAtTheKeyFile()
	{
		var error = Assert.Throws<FocusRefException>(() => _env.Resolver.Resolve(_env.Session, new FocusRefRequest("file", Path: KeyFile())));

		Assert.Contains("cannot be referenced", error.Message);
	}

	[Fact]
	public async Task TC_AM_77_FilePreview_RefusesTheKeyFile_OnBothTransports()
	{
		var path = KeyFile();
		_env.WriteBodies("u", "look at " + path);
		var entryId = (await _env.ResultAsync("session.entries", _env.Base.NodeParams()))["entries"]![1]!["entryId"]!.GetValue<string>();
		var args = new System.Text.Json.Nodes.JsonObject { ["nodeId"] = _env.Session.NodeId, ["entryId"] = entryId, ["path"] = path }.ToJsonString();

		Assert.Contains(Constants.FileAccess.DeniedMessage, await _env.ErrorAsync("file.preview", args, TdcpTransport.Relay));
		Assert.Contains(Constants.FileAccess.DeniedMessage, await _env.ErrorAsync("file.preview", args, TdcpTransport.Loopback));
	}

	[Fact]
	public async Task TC_AM_77_FileRead_RefusesAPlantedKeyFileRef_OnBothTransports()
	{
		_env.WriteFile("ok.md", "fine");
		await _env.PostAsync(FocusRefsEnv.ItemWithRefs("File ok.md", FocusRefsEnv.FileRef("ok.md")));
		var handle = _env.Attention.GetItems(_env.Session.NodeId).First(i => i.Title == "File ok.md").Refs.Single().RefId!;
		var ledger = _env.LedgerStore.Load(_env.Session.NodeId);
		ledger.Items.SelectMany(i => i.Refs).Single(r => r.RefId == handle).AbsolutePath = KeyFile();
		_env.LedgerStore.Save(ledger);
		_env.Restart();
		var args = $"{{\"handle\":\"{handle}\"}}";

		Assert.Contains(Constants.FileAccess.DeniedMessage, await _env.ErrorAsync("file.read", args, TdcpTransport.Relay));
		Assert.Contains(Constants.FileAccess.DeniedMessage, await _env.ErrorAsync("file.read", args, TdcpTransport.Loopback));
	}
}

