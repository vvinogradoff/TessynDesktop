using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services.Turns;

/// <summary>TC.RCV.04: the session id of the <c>init</c> event reaches the parsed event, so the journal can record it (FR.36.1).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ClaudeInitEventTests
{
	[Fact]
	public void The_init_event_carries_its_session_id()
	{
		var evt = ClaudeStreamEventParser.TryParseEvent("{\"type\":\"system\",\"subtype\":\"init\",\"session_id\":\"abc-123\",\"model\":\"x\"}");

		Assert.NotNull(evt);
		Assert.Equal("init", evt!.Subtype);
		Assert.Equal("abc-123", evt.SessionId);
	}

	[Fact]
	public void Other_system_events_carry_no_session_id()
	{
		var evt = ClaudeStreamEventParser.TryParseEvent("{\"type\":\"system\",\"subtype\":\"task_progress\",\"session_id\":\"abc-123\",\"description\":\"d\"}");

		Assert.Null(evt!.SessionId);
	}
}
