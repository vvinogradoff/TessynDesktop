using System;

namespace TessynDesktop.Services;

/// <summary>The environment and file system access of <see cref="ClaudeCliLocator"/>, so the lookup can be tested without a Claude install.</summary>
/// <remarks>Created by Claude</remarks>
public interface IClaudeLocatorEnvironment
{
	string? GetEnvironmentVariable(string name);

	bool FileExists(string path);
}

/// <summary>The real environment of <see cref="ClaudeCliLocator"/>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ClaudeLocatorEnvironment : IClaudeLocatorEnvironment
{
	public string? GetEnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);

	public bool FileExists(string path) => System.IO.File.Exists(path);
}
