using System;
using System.Collections.Generic;

namespace TessynDesktop.Models;

/// <summary>The outcome of the last Ollama discovery (FR.16.12): reachable or not, the URL asked, the models listed and when.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record OllamaAvailabilityModel(bool Reachable, string BaseUrl, IReadOnlyList<ClaudeModelInfo> Models, DateTimeOffset CheckedAt);
