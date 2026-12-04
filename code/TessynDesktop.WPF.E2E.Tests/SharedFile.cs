using System.IO;

namespace TessynDesktop.WPF.E2E.Tests;

/// <summary>
/// ISSUE.017: reads a file the app or the daemon may still be writing. Opens it with <c>FileShare.ReadWrite | FileShare.Delete</c> and
/// retries briefly on an <see cref="IOException"/>, so a read at the wrong moment on a loaded PC does not fail the test.
/// </summary>
/// <remarks>Created by Claude</remarks>
internal static class SharedFile
{
	public static string ReadAllText(string path, int attempts = 40, int delayMs = 50)
	{
		for (var attempt = 1; ; attempt++)
		{
			try
			{
				using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
				using var reader = new StreamReader(stream);
				return reader.ReadToEnd();
			}
			catch (IOException) when (attempt < attempts)
			{
				Thread.Sleep(delayMs);
			}
		}
	}
}
