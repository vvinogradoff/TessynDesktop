using TessynDesktop.Services;

namespace TessynDesktop.Tests.Services;

/// <summary>FR.32.17 (TC.HS.35): the daemon host never updates itself; only the WPF launcher writes <c>host\</c>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class HostHasNoSelfUpdateTests
{
	[Fact]
	public void Core_HasNoLegacySelfUpdateService()
	{
		var names = typeof(AppSettingsService).Assembly.GetTypes().Select(t => t.Name).ToList();

		Assert.DoesNotContain("SelfUpdateService", names);
		Assert.DoesNotContain("ISelfUpdateService", names);
	}

	[Fact]
	public void TheHostProject_ReferencesNoSelfUpdate_AndItsExitPathStartsNoProcess()
	{
		var hostDir = FindHostProjectDirectory();
		var sources = Directory.EnumerateFiles(hostDir, "*.cs", SearchOption.AllDirectories)
			.Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
			.ToList();

		Assert.NotEmpty(sources);
		foreach (var file in sources)
		{
			var text = File.ReadAllText(file);
			Assert.DoesNotContain("SelfUpdate", text);
			Assert.DoesNotContain("CheckAndTriggerUpdate", text);
		}

		// DaemonHost.cs is where StopServices lives: it starts nothing when the host ends.
		var host = File.ReadAllText(Path.Combine(hostDir, "DaemonHost.cs"));
		Assert.DoesNotContain("Process.Start", host);
		Assert.DoesNotContain("ProcessStartInfo", host);
	}

	private static string FindHostProjectDirectory()
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
		{
			var candidate = Path.Combine(dir.FullName, "TessynDesktop", "DaemonHost.cs");
			if (File.Exists(candidate))
				return Path.GetDirectoryName(candidate)!;
			candidate = Path.Combine(dir.FullName, "code", "TessynDesktop", "DaemonHost.cs");
			if (File.Exists(candidate))
				return Path.GetDirectoryName(candidate)!;
		}

		throw new DirectoryNotFoundException("The host project (code\\TessynDesktop) was not found above " + AppContext.BaseDirectory);
	}
}
