using System;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>Walks the supervisor chain of a session (<c>SupervisorNodeId</c>).</summary>
/// <remarks>Created by Claude</remarks>
public static class SupervisorChain
{
	private const int MaxHops = 64;

	/// <summary>True when <paramref name="node"/> is a worker, at any depth, of the session <paramref name="ancestorNodeId"/>.</summary>
	public static bool IsBelow(ISessionRegistry registry, SessionNodeModel? node, string ancestorNodeId)
	{
		for (var hops = 0; hops < MaxHops && !string.IsNullOrEmpty(node?.SupervisorNodeId); hops++)
		{
			if (string.Equals(node.SupervisorNodeId, ancestorNodeId, StringComparison.OrdinalIgnoreCase))
				return true;
			node = registry.FindModelByNodeId(node.SupervisorNodeId);
		}

		return false;
	}
}
