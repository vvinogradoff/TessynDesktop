using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;
using Serilog;

namespace TessynDesktop.Services;

/// <remarks>Created by Claude</remarks>
public sealed class ClaudeModelService : IClaudeModelService
{
    private static readonly ILogger _log = Log.ForContext<ClaudeModelService>();

    // Curated static catalog — Anthropic model ids and display names (FR.18.7; the prices were removed, FR.34.18).
    // Update when Anthropic releases new models.
    private static readonly IReadOnlyList<ClaudeModelInfo> CuratedAnthropicModels =
    [
        new("claude-fable-5-2",          "fable",   "Fable 5.2"),
        new("claude-opus-5-5",           "opus",    "Opus 5.5"),
        new("claude-sonnet-5-5",         "sonnet",  "Sonnet 5.5"),
        new(Constants.ClaudeAssist.PreferredModelId, "haiku", "Haiku 5.5"),
    ];

    private readonly IOllamaModelService _ollamaService;
    private readonly IAppSettingsService _appSettings;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly IApiModelRegistry? _apiModels;
    private readonly object _listGate = new();
    private IReadOnlyList<ClaudeModelInfo> _ollamaModels = [];
    private IReadOnlyList<ClaudeModelInfo> _cachedModels;
    private Task? _fetchTask;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _rereadGate = new(1, 1);
    private OllamaAvailabilityModel? _availability;

    public event EventHandler? ModelsUpdated;

    public ClaudeModelService(IOllamaModelService ollamaService, IAppSettingsService appSettings, IUiDispatcher uiDispatcher, IApiModelRegistry? apiModels = null,
        TimeProvider? clock = null)
    {
        _clock         = clock ?? TimeProvider.System;
        _ollamaService = ollamaService;
        _appSettings   = appSettings;
        _uiDispatcher  = uiDispatcher;
        _apiModels     = apiModels;

        // Anthropic models are immediately available from the curated catalog, and so are the API models (FR.34.9): both come from local state, and
        // no provider is called to build the list. Ollama models are appended once EnsureModelsLoadedAsync() is called.
        _cachedModels = BuildList();

        if (_apiModels is not null)
            _apiModels.Changed += OnApiModelsChanged;
    }

    public IReadOnlyList<ClaudeModelInfo> GetCachedModels() => _cachedModels;

    public Task EnsureModelsLoadedAsync()
    {
        lock (this)
        {
            _fetchTask ??= DiscoverOllamaAndMergeAsync();
        }
        return _fetchTask;
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        // Not the once-per-launch task: ask again now, so a model pulled since the launch, or a changed Ollama URL, shows up.
        // The once-per-launch task is only satisfied by a refresh that worked: a cancelled or faulted one must not become the task that every later
        // EnsureModelsLoadedAsync returns.
        // The API models are re-read with it (FR.34.9, FR.12.34).
        await DiscoverOllamaAndMergeAsync(cancellationToken);
        lock (this)
        {
            _fetchTask = Task.CompletedTask;
        }
    }

    private async Task DiscoverOllamaAndMergeAsync(CancellationToken cancellationToken = default)
    {
        await DiscoverCoreAsync(cancellationToken);
        _uiDispatcher.Post(() => ModelsUpdated?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>
    /// FR.16.12: re-reads Ollama when the last discovery (any path) is older than <paramref name="maxAge"/>; concurrent callers share one read.
    /// A failed read empties the list, as discovery does. <see cref="ModelsUpdated"/> is raised only when the list of ids changed.
    /// </summary>
    public async Task<OllamaAvailabilityModel> RefreshOllamaAsync(TimeSpan maxAge, CancellationToken cancellationToken = default)
    {
        if (FreshAvailability(maxAge) is { } fresh)
            return fresh;

        await _rereadGate.WaitAsync(cancellationToken);
        try
        {
            if (FreshAvailability(maxAge) is { } readMeanwhile)
                return readMeanwhile;

            var (availability, changed) = await DiscoverCoreAsync(cancellationToken);
            if (changed)
                _uiDispatcher.Post(() => ModelsUpdated?.Invoke(this, EventArgs.Empty));
            return availability;
        }
        finally
        {
            _rereadGate.Release();
        }
    }

    private OllamaAvailabilityModel? FreshAvailability(TimeSpan maxAge)
    {
        lock (_listGate)
            return _availability is { } a && _clock.GetUtcNow() - a.CheckedAt <= maxAge ? a : null;
    }

    private async Task<(OllamaAvailabilityModel Availability, bool Changed)> DiscoverCoreAsync(CancellationToken cancellationToken)
    {
        string ollamaBaseUrl;
        lock (_appSettings.SyncRoot)
            ollamaBaseUrl = _appSettings.Settings.OllamaBaseUrl;

        var result = await _ollamaService.DiscoverAsync(ollamaBaseUrl, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested(); // the lookup swallows a cancel and answers "none": do not replace the list with that

        if (result.Models.Count > 0)
            _log.Information("Discovered {Count} Ollama models", result.Models.Count);

        var availability = new OllamaAvailabilityModel(result.Reachable, ollamaBaseUrl, result.Models.ToList(), _clock.GetUtcNow());
        bool changed;
        lock (_listGate)
        {
            changed       = !_ollamaModels.Select(m => m.Id).SequenceEqual(availability.Models.Select(m => m.Id));
            _ollamaModels = availability.Models;
            _cachedModels = BuildList();
            _availability = availability;
        }
        return (availability, changed);
    }

    /// <summary>An API model was saved or deleted (FR.34.9): re-merge synchronously, so the next turn already sees it, then tell the listeners.</summary>
    private void OnApiModelsChanged(object? sender, EventArgs e)
    {
        lock (_listGate)
            _cachedModels = BuildList();
        _uiDispatcher.Post(() => ModelsUpdated?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>Curated Claude models, then the discovered Ollama ones, then the API models (the order of the Local and API groups).</summary>
    private IReadOnlyList<ClaudeModelInfo> BuildList()
    {
        var list = CuratedAnthropicModels.Concat(_ollamaModels);
        if (_apiModels is not null)
            list = list.Concat(_apiModels.GetAll().Select(ToInfo));
        return list.ToList();
    }

    private static ClaudeModelInfo ToInfo(ApiModelDefinition model) =>
        new(model.Id, string.Empty, model.DisplayName, ModelProvider.Api, SupportsTools: true,
            SupportsReasoning: model.SupportsReasoning, SupportsVision: model.SupportsVision);
}
