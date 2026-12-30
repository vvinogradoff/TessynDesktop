using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Tessyn.Web.Tests.Support;

/// <summary>Keeps every log line, with its exception, as text.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class RecordingLoggerProvider : ILoggerProvider
{
	private readonly ConcurrentQueue<string> _lines = new();

	public IReadOnlyList<string> Lines => [.. _lines];

	public ILogger CreateLogger(string categoryName)
	{
		return new Recorder(_lines);
	}

	public void Dispose()
	{
	}

	private sealed class Recorder : ILogger
	{
		private readonly ConcurrentQueue<string> _lines;

		public Recorder(ConcurrentQueue<string> lines)
		{
			_lines = lines;
		}

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull
		{
			return null;
		}

		public bool IsEnabled(LogLevel logLevel)
		{
			return true;
		}

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
		{
			_lines.Enqueue(formatter(state, exception) + " " + exception);
		}
	}
}
