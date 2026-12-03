using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Filters;
using TessynDesktop.Services;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>
/// Keeps the Information lines of <see cref="OrchestrationPolicy"/> (its logger is a static, created on first use), so TC.DOM.28 can read them. The
/// capture is installed by a module initializer, before any test touches the policy; every other source is filtered out, so the rest of the
/// suite stays as silent as before.
/// </summary>
/// <remarks>Created by Claude</remarks>
internal static class OrchestrationLogCapture
{
	private static readonly Sink _sink = new();

	[ModuleInitializer]
	internal static void Install() =>
		Log.Logger = new LoggerConfiguration()
			.MinimumLevel.Information()
			.Filter.ByIncludingOnly(Matching.FromSource<OrchestrationPolicy>())
			.WriteTo.Sink(_sink)
			.CreateLogger();

	/// <summary>The rendered policy lines that mention <paramref name="marker"/> (a node id of the calling test), oldest first.</summary>
	public static IReadOnlyList<string> LinesWith(string marker)
	{
		lock (_sink.Events)
			return _sink.Events.Where(e => e.Level == LogEventLevel.Information).Select(e => e.RenderMessage()).Where(l => l.Contains(marker)).ToList();
	}

	private sealed class Sink : ILogEventSink
	{
		public List<LogEvent> Events { get; } = [];

		public void Emit(LogEvent logEvent)
		{
			lock (Events)
				Events.Add(logEvent);
		}
	}
}
