namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>An Anthropic HTTP answer: status, JSON body and, for a message, the usage and stop reason.</summary>
/// <param name="Status">HTTP status to return to the client.</param>
/// <param name="Body">Anthropic JSON (message or error).</param>
/// <param name="Usage">Mapped usage; null for errors.</param>
/// <param name="StopReason">Anthropic stop reason; null for errors.</param>
/// <param name="Warnings">Notes for the gateway log.</param>
/// <remarks>Created by Claude</remarks>
public sealed record TranslatedResponse(
	int Status,
	string Body,
	ApiModelUsage? Usage,
	string? StopReason,
	IReadOnlyList<string> Warnings);
