using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.Models.Remote;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Tests;

/// <summary>TC.SCH.18 (FR.14.18): the delete confirmation lists the session's schedules; Cancel changes nothing.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ScheduleDeleteConfirmationTests
{
	private static readonly DateTimeOffset At = new(2099, 5, 1, 9, 0, 0, TimeSpan.Zero);
	private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("plus2", TimeSpan.FromHours(2), "plus2", "plus2");

	private readonly TreeBuilder _b = new();
	private readonly FakeTessynClient _client = new();
	private readonly FakeDialogPresenter _presenter = new();
	private readonly List<string> _messages = [];

	private sealed class NoFolders : IFolderPicker
	{
		public Task<string?> PickAsync(string title) => Task.FromResult<string?>(null);
	}

	private async Task<TreeViewModel> LoadedTreeAsync(bool accept, string blockedBy, params TreeDeleteScheduleDto[] schedules)
	{
		_client.Directories = [_b.Directory("d1", "Repo", [], _b.Session("s1", "Watcher"))];
		_client.DeleteNodeHandler = (_, force) => force ? new TreeDeleteResult(true, null) : new TreeDeleteResult(false, blockedBy, schedules.Length == 0 ? null : schedules);
		_presenter.Answer = d =>
		{
			_messages.Add(d.Message);
			if (accept)
				d.AcceptCommand.Execute(null);
			else
				d.CancelCommand.Execute(null);
			return Task.CompletedTask;
		};
		var operations = new TreeOperations(_client, new DialogService(_presenter, new ImmediateUiDispatcher()), new NoFolders(), NullLogger<TreeOperations>.Instance, Zone);
		var tree = new TreeViewModel(_client, new ImmediateUiDispatcher(), NullLogger<TreeViewModel>.Instance, TimeSpan.Zero, operations,
			new TreeNodeInfoLoader(_client, NullLogger<TreeNodeInfoLoader>.Instance));
		await tree.LoadAsync();
		tree.SelectNodeById("s1");
		return tree;
	}

	private IEnumerable<string> DeleteCalls() => _client.Calls.Where(c => c.StartsWith("tree.deleteNode", StringComparison.Ordinal));

	private static TreeDeleteScheduleDto Row(string note, int hours, ScheduleKindDto kind = ScheduleKindDto.At) => new(note, kind, At.AddHours(hours), null);

	[Fact]
	public async Task TheTranscriptConfirmation_KeepsItsText_AndListsTheSchedulesWithLocalTimes()
	{
		var tree = await LoadedTreeAsync(accept: true, "sessionFile", Row("Slack watcher", 0), new TreeDeleteScheduleDto("", ScheduleKindDto.Cron, At.AddHours(1), "0 10 * * *"), new TreeDeleteScheduleDto("  ", ScheduleKindDto.Delay, null, null));

		await tree.Operations!.DeleteAsync(tree.FindNode("s1"));

		var expected = "\"Watcher\" has a transcript file. Deleting it removes the file too and cannot be undone.\n\n"
			+ "It has 3 schedule(s), which will be removed too:\n"
			+ "Slack watcher (2099-05-01 11:00)\n"
			+ "Repeating (2099-05-01 12:00)\n"
			+ "Scheduled (no next time)";
		Assert.Equal(expected, Assert.Single(_messages));
		Assert.Equal(["tree.deleteNode:s1:False", "tree.deleteNode:s1:True"], DeleteCalls());
	}

	[Fact]
	public async Task SchedulesAlone_AreConfirmed_AndCancelChangesNothing()
	{
		var tree = await LoadedTreeAsync(accept: false, "schedules", Row("check the build", 0));

		await tree.Operations!.DeleteAsync(tree.FindNode("s1"));

		Assert.Equal("Delete \"Watcher\"?\n\nIt has 1 schedule(s), which will be removed too:\ncheck the build (2099-05-01 11:00)", Assert.Single(_messages));
		Assert.Equal(["tree.deleteNode:s1:False"], DeleteCalls());
		Assert.NotNull(tree.FindNode("s1"));
	}

	[Fact]
	public async Task MoreThanFive_AreCutWithACount()
	{
		var rows = Enumerable.Range(1, 8).Select(i => Row("note " + i.ToString(CultureInfo.InvariantCulture), i)).ToArray();
		var tree = await LoadedTreeAsync(accept: false, "schedules", rows);

		await tree.Operations!.DeleteAsync(tree.FindNode("s1"));

		var lines = Assert.Single(_messages).Split('\n');
		Assert.Contains("It has 8 schedule(s), which will be removed too:", lines);
		Assert.Equal(5, lines.Count(l => l.StartsWith("note ", StringComparison.Ordinal)));
		Assert.Equal("and 3 more", lines[^1]);
	}

	[Fact]
	public async Task ARunningSession_IsOnlyExplained()
	{
		var tree = await LoadedTreeAsync(accept: true, "running", Row("wake", 0));

		await tree.Operations!.DeleteAsync(tree.FindNode("s1"));

		Assert.Equal(["tree.deleteNode:s1:False"], DeleteCalls());
		Assert.DoesNotContain("schedule", Assert.Single(_messages));
	}
}
