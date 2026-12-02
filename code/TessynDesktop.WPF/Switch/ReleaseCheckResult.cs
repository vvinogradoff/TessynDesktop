namespace TessynDesktop.WPF.Switch;

/// <summary>The outcome of <see cref="GitHubReleaseChecker.CheckAsync"/>.</summary>
/// <param name="Status">How the look ended.</param>
/// <param name="Release">The release for <see cref="ReleaseCheckStatus.Found"/> and <see cref="ReleaseCheckStatus.NotModified"/> (the one read before); otherwise null.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ReleaseCheckResult(ReleaseCheckStatus Status, ReleaseInfo? Release);
