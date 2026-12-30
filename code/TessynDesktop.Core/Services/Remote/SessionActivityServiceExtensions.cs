using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>Loads session activity ahead of a request that needs it for many sessions.</summary>
/// <remarks>Created by Claude</remarks>
public static class SessionActivityServiceExtensions
{
	/// <summary>
	/// Reads the activity of <paramref name="nodes"/> into the service's cache on the thread pool (ISSUE.021). Requests are served on the
	/// daemon's UI thread, and after a daemon start that cache is empty: reading hundreds of session files there stops every other request.
	/// Await it before a loop over <see cref="ISessionActivityService.GetActivity"/>; the loop then only compares file stamps.
	/// </summary>
	public static Task WarmAsync(this ISessionActivityService activity, IEnumerable<SessionNodeModel> nodes, CancellationToken ct = default)
	{
		var list = nodes.ToList();
		var options = new ParallelOptions { MaxDegreeOfParallelism = Constants.Remote.ActivityWarmParallelism, CancellationToken = ct };
		return Task.Run(() => Parallel.ForEach(list, options, node => activity.GetActivity(node)), ct);
	}
}
