using System.Diagnostics;
using Xunit.Abstractions;

namespace Tessyn.Web.E2E.Tests.Harness;

/// <summary>Runs npm and Playwright and shows their output in the test's.</summary>
/// <remarks>Created by Claude</remarks>
public static class CommandLine
{
	/// <summary>Runs one file of e2e-fullstack against a running server and returns Playwright's exit code.</summary>
	public static Task<int> RunBrowserTestAsync(string specFile, IReadOnlyDictionary<string, string> environment, ITestOutputHelper output)
	{
		return RunAsync(["npx", "playwright", "test", "--config", "playwright.fullstack.config.ts", specFile], WebServerProcess.ClientApp, environment, output);
	}

	public static async Task<int> RunAsync(string[] command, string workingDirectory, IReadOnlyDictionary<string, string> environment, ITestOutputHelper output)
	{
		var info = new ProcessStartInfo("cmd.exe")
		{
			WorkingDirectory = workingDirectory,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
		};
		info.ArgumentList.Add("/c");
		foreach (var part in command)
			info.ArgumentList.Add(part);
		foreach (var (key, value) in environment)
			info.Environment[key] = value;

		using var process = Process.Start(info)!;
		process.OutputDataReceived += (_, e) => { if (e.Data is not null) output.WriteLine(e.Data); };
		process.ErrorDataReceived += (_, e) => { if (e.Data is not null) output.WriteLine(e.Data); };
		process.BeginOutputReadLine();
		process.BeginErrorReadLine();
		await process.WaitForExitAsync();
		return process.ExitCode;
	}
}
