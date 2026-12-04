namespace TessynDesktop.Tests.Support;

/// <summary>
/// ISSUE.017: tests that start real child processes (powershell, cmd, the fake claude and codex) run one after another, never in
/// parallel with each other, so a starved machine does not push the spawn, the wait and the kill past their deadlines.
/// </summary>
/// <remarks>Created by Claude</remarks>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessSpawnCollection
{
	public const string Name = "ProcessSpawn";
}
