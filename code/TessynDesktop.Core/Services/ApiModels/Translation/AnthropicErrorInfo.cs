namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>An upstream error expressed the Anthropic way.</summary>
/// <param name="Status">HTTP status the client should see.</param>
/// <param name="Type">Anthropic error.type.</param>
/// <param name="Message">Cleaned, truncated message.</param>
/// <remarks>Created by Claude</remarks>
public sealed record AnthropicErrorInfo(int Status, string Type, string Message);
