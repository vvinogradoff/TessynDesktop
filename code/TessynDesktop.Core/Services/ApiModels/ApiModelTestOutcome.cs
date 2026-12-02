namespace TessynDesktop.Services.ApiModels;

/// <summary>The outcome of the Test button (FR.34.8).</summary>
/// <remarks>Created by Claude</remarks>
public enum ApiModelTestOutcome
{
	CallsTools,
	AnswersButNoToolCall,
	KeyRejected,
	ModelUnknown,
	Reachable,
	Unreachable,
}
