using System;
using System.Collections.Generic;
using System.IO;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services.Engines;

/// <summary>TC.CX.46: finding the Claude CLI (FR.33.21): the path or PATH lookup, and the 15 s cache of <see cref="ClaudeCliAvailability"/>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ClaudeCliLocatorTests : IDisposable
{
	private const string BinFolder = @"C:\Tools\bin";

	private readonly FakeClaudeEnvironment _env = new();
	private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "cm_test_claude_cli_" + Path.GetRandomFileName());
	private readonly AppSettingsService _settings;

	public ClaudeCliLocatorTests()
	{
		Directory.CreateDirectory(_tempDir);
		_settings = new AppSettingsService(_tempDir);
		_env.Path = @"C:\Windows;" + BinFolder;
	}

	public void Dispose() => Directory.Delete(_tempDir, recursive: true);

	[Theory]
	[InlineData("claude.exe")]
	[InlineData("claude.cmd")]
	[InlineData("claude.bat")]
	public void A_bare_name_is_found_on_the_PATH_with_each_executable_extension(string file)
	{
		_env.Files.Add(Path.Combine(BinFolder, file));

		Assert.Equal(Path.Combine(BinFolder, file), new ClaudeCliLocator(_env).Locate("claude"));
		Assert.Equal(Path.Combine(BinFolder, file), new ClaudeCliLocator(_env).Locate(null));   // blank means "claude"
	}

	[Fact]
	public void A_bare_name_on_no_PATH_folder_is_missing_and_an_extensionless_shim_does_not_count()
	{
		_env.Files.Add(Path.Combine(BinFolder, "claude"));   // an npm shell shim: not startable

		Assert.Null(new ClaudeCliLocator(_env).Locate("claude"));
	}

	[Fact]
	public void An_absolute_path_is_found_as_written_or_with_an_extension_and_a_missing_file_is_not()
	{
		_env.Files.Add(@"D:\Apps\claude.exe");
		_env.Files.Add(@"D:\Apps\cc.cmd");

		var locator = new ClaudeCliLocator(_env);

		Assert.Equal(@"D:\Apps\claude.exe", locator.Locate(@"D:\Apps\claude.exe"));
		Assert.Equal(@"D:\Apps\claude.exe", locator.Locate(@"""D:\Apps\claude"""));
		Assert.Equal(@"D:\Apps\cc.cmd", locator.Locate(@"D:\Apps\cc"));
		Assert.Null(locator.Locate(@"D:\Apps\missing.exe"));
	}

	[Fact]
	public void The_result_is_cached_for_15_seconds_and_a_changed_path_is_probed_at_once()
	{
		var time = new ManualTime();
		var sut  = new ClaudeCliAvailability(_settings, new ClaudeCliLocator(_env), time);
		_settings.Settings.ClaudePath = "claude";

		Assert.False(sut.IsAvailable());

		_env.Files.Add(Path.Combine(BinFolder, "claude.exe"));
		time.Advance(TimeSpan.FromSeconds(Constants.ClaudeCli.ProbeCacheSeconds - 1));
		Assert.False(sut.IsAvailable());   // still the cached answer

		time.Advance(TimeSpan.FromSeconds(2));
		Assert.True(sut.IsAvailable());    // re-probed after the cache time

		_settings.Settings.ClaudePath = @"D:\Nowhere\claude.exe";
		Assert.False(sut.IsAvailable());   // a settings change does not wait
	}

	private sealed class FakeClaudeEnvironment : IClaudeLocatorEnvironment
	{
		public string? Path { get; set; }

		public HashSet<string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

		public string? GetEnvironmentVariable(string name) => name == Constants.ClaudeCli.PathVariable ? Path : null;

		public bool FileExists(string path) => Files.Contains(path);
	}

	private sealed class ManualTime : TimeProvider
	{
		private DateTimeOffset _now = new(2026, 12, 2, 8, 0, 0, TimeSpan.Zero);

		public override DateTimeOffset GetUtcNow() => _now;

		public void Advance(TimeSpan by) => _now += by;
	}
}
