using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;

namespace TessynDesktop.Tests.Services;

/// <summary>A turn service whose turns end as the test says: at once with <see cref="Next"/>, or however <see cref="Handler"/> decides.</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class ScheduleTestTurns : ISessionTurnService
{
	private readonly SemaphoreSlim _lock = new(1, 1);

	public List<string> Prompts { get; } = [];
	public List<TurnOriginModel?> Origins { get; } = [];

	public TurnResultModel Next { get; set; } = Ok;

	public Func<CancellationToken, Task<TurnResultModel>>? Handler { get; set; }

	public static TurnResultModel Ok => new("ok", null);

	public static TurnResultModel Error(string message = "boom") => new(string.Empty, null, IsError: true, ErrorMessage: message);

	public SemaphoreSlim GetTurnLock(string nodeId) => _lock;

	public Task<TurnResultModel> RunTurnAsync(SessionNodeModel node, string prompt, TurnSource source, CancellationToken cancellationToken = default) =>
		RunTurnAsync(node, prompt, source, null, cancellationToken);

	public Task<TurnResultModel> RunTurnAsync(SessionNodeModel node, string prompt, TurnSource source, TurnOptionsModel? options,
		CancellationToken cancellationToken = default, TurnOriginModel? origin = null)
	{
		lock (Prompts)
		{
			Prompts.Add(prompt);
			Origins.Add(origin);
		}
		return Handler?.Invoke(cancellationToken) ?? Task.FromResult(Next);
	}

	public bool CancelTurn(string nodeId) => false;

	public string? ResolveProfileName(SessionNodeModel node) => null;
}
