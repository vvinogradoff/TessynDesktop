using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.State;
using TessynDesktop.WPF.Tests.Fakes;
using TessynDesktop.WPF.ViewModels;
using TessynDesktop.WPF.Views;

namespace TessynDesktop.WPF.Tests;

/// <summary>
/// FR.1.15 (TC.RT.16 to TC.RT.18): a session picked in the Recent tab or a Tags list is selected in the tree while the Sessions tab is behind it. A hidden list cannot scroll, so the
/// tree scrolls to the row when the Sessions tab comes back to the front, also when the picked session already was the selected one. A tab switch without a pick leaves the tree
/// where the user scrolled it. The panels sit in a real docking area, as in the app.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class TreeScrollOnShowTests
{
	private readonly FakeTessynClient _client = new();
	private readonly TreeBuilder _b = new();
	private readonly ImmediateUiDispatcher _ui = new();

	/// <summary>Two directories of 120 sessions each: the first expanded, the second collapsed. Either directory's late sessions lie far below the visible rows.</summary>
	private async Task<TreeViewModel> LoadAsync()
	{
		_client.Directories =
		[
			_b.Directory("d1", "First", [], Enumerable.Range(1, 120).Select(i => _b.Session($"a{i}", $"Alpha {i}")).ToArray()),
			_b.Directory("d2", "Second", [], Enumerable.Range(1, 120).Select(i => _b.Session($"b{i}", $"Beta {i}")).ToArray()),
		];
		var tree = new TreeViewModel(_client, _ui, NullLogger<TreeViewModel>.Instance, TimeSpan.Zero);
		tree.RestoreExpansion(["d1"]);
		await tree.LoadAsync();
		return tree;
	}

	/// <summary>TC.RT.16: picked in the Recent tab (the tree's tab is behind it): in an expanded directory, and in a collapsed one, which the pick expands.</summary>
	[Theory]
	[InlineData("a95")]
	[InlineData("b100")]
	public async Task ASessionPickedWhileTheSessionsTabIsBehindAnother_IsInViewWhenTheSessionsTabComesBack(string nodeId)
	{
		var tree = await LoadAsync();
		StaTestRunner.Run(() =>
		{
			var (area, window, panel) = Build(tree);
			try
			{
				var (list, scroller) = Parts(panel);
				Assert.True(panel.IsVisible, "Precondition: the Sessions tab is in front");
				Assert.Equal(0, scroller.VerticalOffset);

				ShowTab(area, Constants.DockedShell.RecentPanelId);
				Assert.False(panel.IsVisible, "Precondition: the Recent tab hides the tree");

				Assert.True(tree.SelectNodeById(nodeId));   // what a click on a Recent or Tags row does (SessionListsHost.Open)
				Pump();
				ShowTab(area, Constants.DockedShell.SessionsPanelId);

				Assert.Equal(nodeId, tree.SelectedNode?.Id);
				Assert.True(IsRowInView(list, scroller, tree.SelectedNode!), $"The row of {nodeId} is in view (offset {scroller.VerticalOffset})");
			}
			finally
			{
				window.Close();
			}
		});
	}

	/// <summary>TC.RT.17: the user scrolled the tree away from the selected session, then picks that same session in the Recent tab: the tree shows its row again.</summary>
	[Fact]
	public async Task PickingTheSelectedSessionAgain_WhileTheSessionsTabIsBehind_ScrollsBackToItsRow()
	{
		var tree = await LoadAsync();
		StaTestRunner.Run(() =>
		{
			var (area, window, panel) = Build(tree);
			try
			{
				var (list, scroller) = Parts(panel);
				tree.SelectNodeById("a95");
				Pump();
				Assert.True(IsRowInView(list, scroller, tree.SelectedNode!), "Precondition: the selection was scrolled to");
				scroller.ScrollToTop();
				Pump();
				Assert.False(IsRowInView(list, scroller, tree.SelectedNode!), "Precondition: the user scrolled away from the selected row");

				ShowTab(area, Constants.DockedShell.RecentPanelId);
				Assert.True(tree.SelectNodeById("a95"));
				Pump();
				ShowTab(area, Constants.DockedShell.SessionsPanelId);

				Assert.True(IsRowInView(list, scroller, tree.SelectedNode!), $"The row of a95 is in view again (offset {scroller.VerticalOffset})");
			}
			finally
			{
				window.Close();
			}
		});
	}

	/// <summary>TC.RT.18: switching to another tab and back without a pick is no reason to scroll: the tree stays where the user scrolled it, even with the selected row out of view.</summary>
	[Fact]
	public async Task ATabSwitchWithoutAPick_LeavesTheTreeWhereTheUserScrolledIt()
	{
		var tree = await LoadAsync();
		StaTestRunner.Run(() =>
		{
			var (area, window, panel) = Build(tree);
			try
			{
				var (list, scroller) = Parts(panel);
				tree.SelectNodeById("a2");
				Pump();
				scroller.ScrollToVerticalOffset(60);
				Pump();
				Assert.Equal(60, scroller.VerticalOffset);
				Assert.False(IsRowInView(list, scroller, tree.SelectedNode!), "Precondition: the selected row is out of view");

				ShowTab(area, Constants.DockedShell.RecentPanelId);
				ShowTab(area, Constants.DockedShell.SessionsPanelId);

				Assert.Equal(60, scroller.VerticalOffset);
			}
			finally
			{
				window.Close();
			}
		});
	}

	/// <summary>TC.RT.16, any way of hiding the panel (an auto-hidden pane that slid in, a hidden floating window): the selection made meanwhile is scrolled to when it shows.</summary>
	[Fact]
	public async Task ASelectionMadeWhileThePanelIsCollapsed_IsScrolledToWhenItShows()
	{
		var tree = await LoadAsync();
		StaTestRunner.Run(() =>
		{
			var panel = new TreePanel { DataContext = tree };
			var window = new Window { Content = panel, Width = 340, Height = 500, Left = -3000, Top = -3000, ShowActivated = false, ShowInTaskbar = false };
			window.Show();
			try
			{
				Pump();
				var (list, scroller) = Parts(panel);
				panel.Visibility = Visibility.Collapsed;
				Pump();

				Assert.True(tree.SelectNodeById("b100"));
				Pump();
				panel.Visibility = Visibility.Visible;
				Pump();

				Assert.True(IsRowInView(list, scroller, tree.SelectedNode!), $"The row of b100 is in view (offset {scroller.VerticalOffset})");
			}
			finally
			{
				window.Close();
			}
		});
	}

	/// <summary>TC.RT.17: the pick of the selected session changes no selection, so the tree says separately that the row is to be shown.</summary>
	[Fact]
	public async Task SelectNodeById_AsksToRevealTheRow_AlsoWhenTheNodeAlreadyIsTheSelectedOne()
	{
		var tree = await LoadAsync();
		var revealed = new List<string>();
		var changed = new List<string>();
		tree.RevealRequested += (_, node) => revealed.Add(node.Id);
		tree.SelectionChanged += (_, node) => changed.Add(node.Id);

		Assert.True(tree.SelectNodeById("b100"));
		Assert.True(tree.SelectNodeById("b100"));
		Assert.False(tree.SelectNodeById("unknown"));

		Assert.Equal(["b100", "b100"], revealed);
		Assert.Equal(["b100"], changed);
	}

	private static (DockingArea Area, Window Window, TreePanel Panel) Build(TreeViewModel tree)
	{
		var panel = new TreePanel { DataContext = tree };
		var state = new MemoryClientState();
		var area = new DockingArea(new Border { MinWidth = 100 });
		var window = new Window { Content = area, Width = 1000, Height = 600, Left = -3000, Top = -3000, ShowActivated = false, ShowInTaskbar = false };
		List<ShellPanelDefinition> panels =
		[
			new() { Id = Constants.DockedShell.SessionsPanelId, Title = "Sessions", Content = panel, IsLeft = true },
			new() { Id = Constants.DockedShell.RecentPanelId, Title = "Recent", Content = new Border(), IsLeft = true },
			new() { Id = Constants.DockedShell.TagsPanelId, Title = "Tags", Content = new Border(), IsLeft = true },
			new() { Id = Constants.DockedShell.FocusPanelId, Title = "Focus", Content = new Border(), IsLeft = false },
		];
		var memory = new ShellLayoutMemory(new ClientSettingsStore(state, NullLogger<ClientSettingsStore>.Instance), state, false);
		area.BuildShell(panels, memory, new CapturingLogger<DockingArea>(), () => ([new MonitorBounds(0, 0, 1920, 1080)], new MonitorBounds(0, 0, 1920, 1080)));
		window.Show();
		window.UpdateLayout();
		Pump();
		return (area, window, panel);
	}

	/// <summary>The user clicks the tab of a panel of the left pane.</summary>
	private static void ShowTab(DockingArea area, string panelId)
	{
		area.FindPanel(panelId)!.IsSelected = true;
		Pump();
	}

	private static (ListBox List, ScrollViewer Scroller) Parts(TreePanel panel)
	{
		var list = (ListBox)panel.FindName("RowList");
		return (list, FindDescendant<ScrollViewer>(list)!);
	}

	/// <summary>Runs the dispatcher until the deferred work (layout, the Loaded-priority scroll) is done.</summary>
	private static void Pump()
	{
		for (var i = 0; i < 3; i++)
			Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, () => { });
	}

	/// <summary>The row is realised and lies wholly inside the visible part of the list.</summary>
	private static bool IsRowInView(ListBox list, ScrollViewer scroller, object item)
	{
		if (list.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem { IsVisible: true } row)
			return false;

		var bounds = row.TransformToAncestor(scroller).TransformBounds(new Rect(row.RenderSize));
		return bounds.Top >= -0.5 && bounds.Bottom <= scroller.ActualHeight + 0.5;
	}

	private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			if (child is T match)
				return match;

			if (FindDescendant<T>(child) is { } deeper)
				return deeper;
		}

		return null;
	}
}
