using System.Collections.Generic;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;

namespace TessynDesktop.Tests.Services;

/// <summary>Records what the user would have been notified of.</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class ScheduleTestChannels : IUserMessageChannels
{
	public List<(string NodeId, string Message)> Sent { get; } = [];
	public List<(string Title, string Message)> WithoutSession { get; } = [];

	public Task<IReadOnlyList<string>> NotifyAsync(SessionNodeModel node, string message)
	{
		Sent.Add((node.NodeId, message));
		return Task.FromResult<IReadOnlyList<string>>([]);
	}

	public Task<IReadOnlyList<string>> NotifyWithoutSessionAsync(string title, string message)
	{
		WithoutSession.Add((title, message));
		return Task.FromResult<IReadOnlyList<string>>([]);
	}
}
