using System;
using System.IO;

namespace TessynDesktop.Tests.Support;

/// <summary>
/// Cleanup of a test directory that may contain directory junctions (the junction tests of FocusRefs and AttachmentHardening).
/// <c>Directory.Delete(path, recursive: true)</c> fails with <see cref="UnauthorizedAccessException"/> on the junction itself when a tree contains
/// one on current Windows builds (the delete is refused with access denied, while removing the junction on its own succeeds), which fails the test
/// in <c>Dispose</c> after all of its assertions have passed. So the links are removed first, each one alone and without following it.
/// </summary>
/// <remarks>Created by Claude</remarks>
public static class TestTree
{
	/// <summary>Deletes <paramref name="root"/> and everything in it; reparse points (junctions, symbolic links) are removed, never followed.</summary>
	public static void Delete(string root)
	{
		if (!Directory.Exists(root))
			return;

		RemoveReparsePoints(root);
		Directory.Delete(root, recursive: true);
	}

	private static void RemoveReparsePoints(string directory)
	{
		foreach (var child in Directory.EnumerateDirectories(directory))
		{
			if (new DirectoryInfo(child).Attributes.HasFlag(FileAttributes.ReparsePoint))
				Directory.Delete(child, recursive: false);
			else
				RemoveReparsePoints(child);
		}
	}
}
