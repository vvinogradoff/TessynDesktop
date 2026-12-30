namespace Tessyn.Web.Link;

/// <summary>
/// Once a minute drops what has been held for long enough: buffered events, remembered requests, idle relays and uploads nobody fetched.
/// Session content must leave memory also when nothing happens (FR.37.24).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class RelayHousekeeping : BackgroundService
{
	private readonly AccountRuntimes _runtimes;
	private readonly BlobStore _blobs;
	private readonly TimeProvider _time;
	private readonly ILogger<RelayHousekeeping> _logger;

	public RelayHousekeeping(AccountRuntimes runtimes, BlobStore blobs, TimeProvider time, ILogger<RelayHousekeeping> logger)
	{
		_runtimes = runtimes;
		_blobs = blobs;
		_time = time;
		_logger = logger;
	}

	/// <summary>One round.</summary>
	public void RunOnce()
	{
		_runtimes.Housekeep();
		_blobs.Sweep();
	}

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Constants.Limits.HousekeepingMinutes), _time);
		try
		{
			while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
			{
				try
				{
					RunOnce();
				}
				catch (Exception ex)
				{
					_logger.LogError(ex, "Housekeeping failed; it runs again with the next round");
				}
			}
		}
		catch (OperationCanceledException)
		{
			// The server is stopping.
		}
	}
}
