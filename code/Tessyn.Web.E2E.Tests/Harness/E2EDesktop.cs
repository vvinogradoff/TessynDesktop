namespace Tessyn.Web.E2E.Tests.Harness;

/// <summary>A further account with its own desktop: a daemon over its own data root, connected with that account's link token.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record E2EDesktop(E2EAccount Account, DaemonHarness Daemon, RelayLink Link);
