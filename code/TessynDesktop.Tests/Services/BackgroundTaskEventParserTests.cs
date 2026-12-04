using System.Linq;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>FR.36.6: the streaming CLI's background-task events, in the shapes the spike recorded (Q4).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class BackgroundTaskEventParserTests
{
	[Fact]
	public void Background_tasks_changed_yields_each_task_id_and_description()
	{
		var evt = ClaudeStreamEventParser.TryParseEvent(
			"""{"type":"system","subtype":"background_tasks_changed","tasks":[{"task_id":"b1","run_id":"r","task_type":"local_bash","description":"ping"},{"task_id":"b2","description":"build"}]}""");

		Assert.NotNull(evt);
		Assert.Equal(["b1", "b2"], evt.BackgroundTasks!.Select(t => t.Id));
		Assert.Equal(["ping", "build"], evt.BackgroundTasks!.Select(t => t.Description));
	}

	[Fact]
	public void An_empty_list_is_an_empty_list_not_null()
	{
		var evt = ClaudeStreamEventParser.TryParseEvent("""{"type":"system","subtype":"background_tasks_changed","tasks":[]}""");

		Assert.Empty(evt!.BackgroundTasks!);
	}

	[Fact]
	public void A_task_notification_carries_the_id_status_and_summary()
	{
		var evt = ClaudeStreamEventParser.TryParseEvent(
			"""{"type":"system","subtype":"task_notification","task_id":"b1","status":"stopped","summary":"did not finish"}""");

		Assert.Equal(("b1", "stopped", "did not finish"), (evt!.TaskId, evt.TaskStatus, evt.Content));
		Assert.Null(evt.BackgroundTasks);
	}
}
