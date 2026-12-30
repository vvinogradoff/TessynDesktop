using System.Threading.Channels;

namespace Tessyn.Web.Accounts;

/// <summary>The bounded queue of accepted registrations and password requests and the worker that empties it.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AccountJobQueue : BackgroundService
{
	private readonly Channel<AccountJob> _channel = Channel.CreateBounded<AccountJob>(Constants.Accounts.JobQueueCapacity);
	private readonly AccountRequestService _requests;
	private readonly ILogger<AccountJobQueue> _logger;

	public AccountJobQueue(AccountRequestService requests, ILogger<AccountJobQueue> logger)
	{
		_requests = requests;
		_logger = logger;
	}

	/// <summary>False when the queue is full.</summary>
	public bool TryEnqueue(AccountJob job)
	{
		return _channel.Writer.TryWrite(job);
	}

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		try
		{
			await foreach (var job in _channel.Reader.ReadAllAsync(stoppingToken))
				Process(job);
		}
		catch (OperationCanceledException)
		{
			// The server is stopping.
		}
	}

	private void Process(AccountJob job)
	{
		try
		{
			_requests.Process(job);
		}
		catch (Exception ex)
		{
			// One failed request (a full disk, say) must not end the worker. The message could name the person, so only the kind is logged.
			_logger.LogError("A {Kind} request failed: {Error}", job.Kind, ex.GetType().Name);
		}
	}
}
