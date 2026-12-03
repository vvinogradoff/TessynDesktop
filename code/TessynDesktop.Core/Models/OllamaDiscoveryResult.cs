using System.Collections.Generic;

namespace TessynDesktop.Models;

/// <summary>One Ollama discovery (FR.16.12): whether Ollama answered, and the models it listed. "Answered with no models" differs from "did not answer".</summary>
/// <remarks>Created by Claude</remarks>
public sealed record OllamaDiscoveryResult(bool Reachable, IReadOnlyList<ClaudeModelInfo> Models);
