using System;

namespace TessynDesktop.Services;

/// <summary>
/// How a message written into a running turn ended (FR.12.40). Exactly one of them is called, once: <paramref name="Confirmed"/> when the CLI echoed the
/// message, so it is in the conversation; <paramref name="Unconfirmed"/> when the turn or its process ended without that. They run on the process's reader.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed record InjectionCallbacks(Action Confirmed, Action Unconfirmed);
