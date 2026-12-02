namespace TessynDesktop.WPF.Switch;

/// <summary>The pending-release marker (FR.35): a staged release that is not installed completely yet. It keeps the staging folder alive until a copy succeeded.</summary>
/// <param name="Version">The staged release's version (four parts, as text).</param>
/// <param name="Staging">The staging folder (client files at its root, the host in <c>host\</c>).</param>
/// <param name="State">How far the install is.</param>
/// <param name="HostIncluded">For <see cref="PendingReleaseState.Installing"/>: the copy included <c>host\</c> (no host ran when it was scheduled).</param>
/// <remarks>Created by Claude</remarks>
public sealed record PendingRelease(string Version, string Staging, PendingReleaseState State, bool HostIncluded = false);
