namespace Tessyn.Web.Options;

/// <remarks>Created by Claude</remarks>
public sealed class DeliveryOptions
{
	/// <summary>Attempts to reach the desktop before a request is reported failed.</summary>
	public int MaxAttempts { get; set; } = Constants.Delivery.DefaultMaxAttempts;

	/// <summary>
	/// Seconds to wait before each attempt (the first is normally 0); the last value repeats when there are more attempts than values.
	/// Empty (the default) means <see cref="Constants.Delivery.DefaultBackoffSeconds"/>; it is empty rather than pre-filled because the
	/// configuration binder appends to an existing array instead of replacing it.
	/// </summary>
	public double[] BackoffSeconds { get; set; } = [];

	/// <summary>How long a finished request's outcome stays available to <c>GET /api/requests/{id}</c>.</summary>
	public double OutcomeMinutes { get; set; } = Constants.Delivery.DefaultOutcomeMinutes;
}
