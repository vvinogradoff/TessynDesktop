namespace TessynDesktop.Models;

/// <summary>Represents an AI model available for selection in the command bar (FR.12.3, FR.18.7). Carries no price (FR.34.18).</summary>
public sealed record ClaudeModelInfo(
    /// <summary>Full model ID passed to --model, e.g. "claude-opus-5-5", "gemma4:26b" or "api:deepseek-v4-flash".</summary>
    string Id,
    /// <summary>Short CLI alias passed to --model when available, e.g. "opus". Empty if no alias.</summary>
    string Alias,
    /// <summary>Human-readable display name, e.g. "Opus 5.5". Not shown in dropdown (FR.12.3 uses true IDs).</summary>
    string DisplayName,
    /// <summary>Whether this model is served by Anthropic, a local Ollama instance (FR.12.14) or the API-model gateway (FR.34.9).</summary>
    ModelProvider Provider = ModelProvider.Anthropic,
    /// <summary>Whether this model supports tool/function calling. Anthropic models always do; Ollama models are probed via /api/show; API models are assumed to.</summary>
    bool SupportsTools = true,
    /// <summary>Whether the model offers thinking efforts (FR.34.9). Always true except for an API model whose definition turns reasoning off.</summary>
    bool SupportsReasoning = true,
    /// <summary>Whether the model accepts images (FR.34.9). Only an API model's definition sets it; the other providers keep the catalog default modalities.</summary>
    bool SupportsVision = false);
