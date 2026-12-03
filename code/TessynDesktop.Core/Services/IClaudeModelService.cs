using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// Provides the list of available models. Anthropic models come from a built-in curated
/// catalog (FR.18.7); Ollama models are discovered live from the local Ollama instance
/// on first call. Raises <see cref="ModelsUpdated"/> on the UI thread when the list changes.
/// </summary>
public interface IClaudeModelService
{
    /// <summary>Returns the in-memory cached model list. Always instant; never null.</summary>
    IReadOnlyList<ClaudeModelInfo> GetCachedModels();

    /// <summary>
    /// Ensures the Ollama models have been discovered and merged with the curated Anthropic list.
    /// Only performs the Ollama discovery once per app launch (subsequent calls are no-ops).
    /// Raises <see cref="ModelsUpdated"/> on the UI thread when the list changes.
    /// </summary>
    Task EnsureModelsLoadedAsync();

    /// <summary>
    /// Asks the local Ollama instance again (package J3, <c>models.refresh</c>), whether or not it was asked before, and rebuilds the list. Unlike
    /// <see cref="EnsureModelsLoadedAsync"/> it is not once-per-launch. The default only ensures the first load, so a stand-in need not implement it.
    /// </summary>
    Task RefreshAsync(CancellationToken cancellationToken = default) => EnsureModelsLoadedAsync();

    /// <summary>
    /// FR.16.12: re-reads the Ollama list when the last discovery is older than <paramref name="maxAge"/>, else answers from it; there is no timer.
    /// A successful read replaces the list and raises <see cref="ModelsUpdated"/>; a failed read empties the list. The default, for a stand-in, reports
    /// the cached Ollama models as just read.
    /// </summary>
    Task<OllamaAvailabilityModel> RefreshOllamaAsync(TimeSpan maxAge, CancellationToken cancellationToken = default)
    {
        var models = GetCachedModels().Where(m => m.Provider == ModelProvider.Ollama).ToList();
        return Task.FromResult(new OllamaAvailabilityModel(models.Count > 0, Constants.Ollama.DefaultBaseUrl, models, DateTimeOffset.UtcNow));
    }

    /// <summary>Raised on the UI thread after the model list has been refreshed.</summary>
    event EventHandler? ModelsUpdated;
}
