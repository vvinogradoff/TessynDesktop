using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// Discovers models installed in a locally running Ollama instance (FR.12.13).
/// Returns an empty list silently if Ollama is unreachable.
/// </summary>
public interface IOllamaModelService
{
    Task<IReadOnlyList<ClaudeModelInfo>> GetModelsAsync(string baseUrl, CancellationToken cancellationToken = default);

    /// <summary>
    /// Like <see cref="GetModelsAsync"/>, but tells "Ollama did not answer" from "no models" (FR.16.12). The default, for a stand-in that only
    /// implements <see cref="GetModelsAsync"/>, takes an empty list as "did not answer", as discovery did before.
    /// </summary>
    async Task<OllamaDiscoveryResult> DiscoverAsync(string baseUrl, CancellationToken cancellationToken = default)
    {
        var models = await GetModelsAsync(baseUrl, cancellationToken);
        return new OllamaDiscoveryResult(models.Count > 0, models);
    }
}
