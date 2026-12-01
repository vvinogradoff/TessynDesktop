using System;
using TessynDesktop.Models;

namespace TessynDesktop.Services.ApiModels;

/// <summary>The result of <see cref="ApiEndpointResolver.Resolve"/> (FR.34.3).</summary>
/// <param name="Type">The endpoint type.</param>
/// <param name="Url">For <see cref="ApiModelType.OpenAI"/> the full chat-completions URL. For <see cref="ApiModelType.Anthropic"/> the base; the gateway appends <c>/v1/messages</c>.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ApiEndpoint(ApiModelType Type, Uri Url);
