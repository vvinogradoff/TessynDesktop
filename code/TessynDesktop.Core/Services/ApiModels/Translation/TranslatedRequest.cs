namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>An OpenAI Chat Completions request body, plus what the gateway needs to know about it.</summary>
/// <param name="Json">Compact request JSON.</param>
/// <param name="Stream">The client asked for a streamed answer.</param>
/// <param name="Warnings">Things that were dropped or approximated (server tools, unknown blocks...), for the gateway log.</param>
/// <remarks>Created by Claude</remarks>
public sealed record TranslatedRequest(string Json, bool Stream, IReadOnlyList<string> Warnings);
