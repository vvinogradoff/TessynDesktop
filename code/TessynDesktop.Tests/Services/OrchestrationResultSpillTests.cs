using System;
using System.IO;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>The spill helper of FR.15.21 / FR.15.22: cap, no cap, failed write, name sanitizing, file-name collisions.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class OrchestrationResultSpillTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "cm_spill_" + Path.GetRandomFileName());
	private readonly ManualTimeProvider _clock = new(); // 2026-11-04 12:00:00 UTC

	public OrchestrationResultSpillTests() => Directory.CreateDirectory(_root);

	public void Dispose()
	{
		try { Directory.Delete(_root, recursive: true); }
		catch (IOException) { }
	}

	private string Folder => Path.Combine(_root, Constants.Agent.ResultsFolderName);

	[Fact]
	public void LongText_IsFiledInFull_AndReturnedAsHeadPlusRelativeMarker()
	{
		var full = new string('x', 50) + new string('y', 50);

		var filed = OrchestrationResultSpill.TrySpill(_root, "My Worker", full, 50, out var inline, out var relative, _clock);

		Assert.True(filed);
		Assert.Equal(".tessyn-results/My-Worker-20261104-120000.md", relative);
		Assert.Equal(new string('x', 50) + "\n`… [full result: .tessyn-results/My-Worker-20261104-120000.md]`", inline);
		Assert.Equal(full, File.ReadAllText(Path.Combine(Folder, "My-Worker-20261104-120000.md")));
	}

	[Fact]
	public void TextAtOrBelowTheCap_IsUnchangedAndNothingIsWritten()
	{
		var filed = OrchestrationResultSpill.TrySpill(_root, "W", new string('x', 50), 50, out var inline, out var relative, _clock);

		Assert.False(filed);
		Assert.Equal(new string('x', 50), inline);
		Assert.Equal(string.Empty, relative);
		Assert.False(Directory.Exists(Folder));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("   ")]
	public void NoWorkingDirectory_KeepsTheFullText(string? dir)
	{
		var full = new string('x', 100);

		Assert.False(OrchestrationResultSpill.TrySpill(dir, "W", full, 10, out var inline, out _, _clock));
		Assert.Equal(full, inline);
	}

	[Fact]
	public void FailedWrite_KeepsTheFullText()
	{
		// A file where the working directory should be: the results folder cannot be created under it.
		var notADirectory = Path.Combine(_root, "file.txt");
		File.WriteAllText(notADirectory, "x");
		var full = new string('x', 100);

		Assert.False(OrchestrationResultSpill.TrySpill(notADirectory, "W", full, 10, out var inline, out var relative, _clock));
		Assert.Equal(full, inline);
		Assert.Equal(string.Empty, relative);
	}

	[Fact]
	public void SameNameSameSecond_GetsNumberedSuffixes_NeverOverwrites()
	{
		var first  = new string('a', 100);
		var second = new string('b', 100);
		var third  = new string('c', 100);

		OrchestrationResultSpill.TrySpill(_root, "W", first,  10, out _, out var r1, _clock);
		OrchestrationResultSpill.TrySpill(_root, "W", second, 10, out _, out var r2, _clock);
		OrchestrationResultSpill.TrySpill(_root, "W", third,  10, out _, out var r3, _clock);

		Assert.Equal(".tessyn-results/W-20261104-120000.md", r1);
		Assert.Equal(".tessyn-results/W-20261104-120000-2.md", r2);
		Assert.Equal(".tessyn-results/W-20261104-120000-3.md", r3);
		Assert.Equal(first,  File.ReadAllText(Path.Combine(Folder, "W-20261104-120000.md")));
		Assert.Equal(second, File.ReadAllText(Path.Combine(Folder, "W-20261104-120000-2.md")));
		Assert.Equal(third,  File.ReadAllText(Path.Combine(Folder, "W-20261104-120000-3.md")));
	}

	[Theory]
	[InlineData("Worker A", "Worker-A")]
	[InlineData("  lead  and   trail  ", "lead-and-trail")]
	[InlineData("a/b\\c:d*e?", "abcde")]
	[InlineData("keep-dash_and_underscore", "keep-dash_and_underscore")]
	[InlineData("!!!", "result")]
	[InlineData("", "result")]
	[InlineData(null, "result")]
	public void SanitizeName_FollowsFr15_21(string? name, string expected) =>
		Assert.Equal(expected, OrchestrationResultSpill.SanitizeName(name));

	[Fact]
	public void SanitizeName_CutsAt60Characters() =>
		Assert.Equal(new string('n', 60), OrchestrationResultSpill.SanitizeName(new string('n', 100)));
}
