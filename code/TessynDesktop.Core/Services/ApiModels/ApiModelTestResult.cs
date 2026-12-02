using System;

namespace TessynDesktop.Services.ApiModels;

/// <summary>The result of one Test (FR.34.8). <paramref name="Detail"/> never holds a key.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ApiModelTestResult(ApiModelTestOutcome Outcome, string Detail, TimeSpan Elapsed);
