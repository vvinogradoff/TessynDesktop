using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Views;

/// <summary>The search box and the virtualized session tree.</summary>
/// <remarks>Created by Claude</remarks>
public partial class TreePanel : UserControl
{
	public TreePanel()
	{
		InitializeComponent();
		_dragDrop = new TreeDragDrop(RowList, () => DataContext as TreeViewModel);
		DataContextChanged += OnDataContextChanged;
		IsVisibleChanged += OnIsVisibleChanged;
	}

	private TreeViewModel? _observed;

	/// <summary>The selected row is still to be scrolled into view: a hidden list cannot scroll, so a selection made while the panel is hidden waits for it to show.</summary>
	private bool _scrollPending;

	private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
	{
		if (_observed != null)
		{
			_observed.PropertyChanged -= OnTreePropertyChanged;
			_observed.RevealRequested -= OnRevealRequested;
		}

		_observed = e.NewValue as TreeViewModel;
		if (_observed != null)
		{
			_observed.PropertyChanged += OnTreePropertyChanged;
			_observed.RevealRequested += OnRevealRequested;
		}
	}

	/// <summary>
	/// A selection made from code (a session picked in the Recent dropdown or a list, a jump from a reference) scrolls the tree to the row, as a click on a
	/// visible row never needs to. Deferred until the rows the selection expanded are in the list.
	/// </summary>
	private void OnTreePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(TreeViewModel.SelectedNode))
			RequestScroll();
	}

	/// <summary>A session picked elsewhere is scrolled to also when it already was the selected one (FR.1.15).</summary>
	private void OnRevealRequested(object? sender, TreeNodeViewModel node) => RequestScroll();

	/// <summary>
	/// The panel shows again: its tab came to the front of its pane (a session was picked in the Recent or the Tags tab meanwhile), or its auto-hidden pane slid out.
	/// The selection made while it was hidden is scrolled to now (FR.1.15).
	/// </summary>
	private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
	{
		if (e.NewValue is true && _scrollPending)
			QueueScroll();
	}

	private void RequestScroll()
	{
		_scrollPending = true;
		QueueScroll();
	}

	private void QueueScroll() => Dispatcher.InvokeAsync(ScrollSelectionIntoView, System.Windows.Threading.DispatcherPriority.Loaded);

	/// <summary>Scrolls the selected row into view once the panel is shown; while it is hidden (another tab of its pane is in front) the scroll stays pending.</summary>
	private void ScrollSelectionIntoView()
	{
		if (!_scrollPending || !IsVisible)
			return;

		_scrollPending = false;
		if (_observed?.SelectedNode is { } node && _observed.Rows.Contains(node))
			RowList.ScrollIntoView(node);
	}

	private readonly TreeDragDrop _dragDrop;

	/// <summary>The modifier keys held now; a seam so a view test can press Ctrl+Up without a real keyboard (the system key state cannot be set from a test).</summary>
	public Func<ModifierKeys> CurrentModifiers { get; set; } = () => Keyboard.Modifiers;

	/// <summary>A group's or a session's tooltip shows its path on disk and git origin: asked once, when the tooltip first opens.</summary>
	private async void OnRowToolTipOpening(object sender, ToolTipEventArgs e)
	{
		if (e.OriginalSource is FrameworkElement { DataContext: TreeNodeViewModel node } && DataContext is TreeViewModel tree)
			await tree.EnsureInfoAsync(node);
	}

	/// <summary>
	/// TreeView keyboard behaviour on the flat list: Right expands a collapsed node or steps to its first child, Left collapses
	/// an expanded node or steps to its parent, Enter/Space toggle. Up/Down/Home/End come from the ListBox.
	/// </summary>
	private void OnTreeKeyDown(object sender, KeyEventArgs e)
	{
		if (sender is not ListBox list || list.DataContext is not TreeViewModel tree || list.SelectedItem is not TreeNodeViewModel node)
			return;

		// FR.1.31 / FR.1.32: Ctrl+Up / Ctrl+Down move a top-level session or a group one place. Handled here (tunnelling) so the ListBox does not take it as a focus move.
		if (e.Key is Key.Up or Key.Down && CurrentModifiers() == ModifierKeys.Control)
		{
			if (tree.Operations != null && TreeOperations.CanMoveStep(node))
			{
				e.Handled = true;
				_ = MoveStepAsync(list, tree, node, e.Key == Key.Up ? -1 : 1);
			}

			return;
		}

		switch (e.Key)
		{
			case Key.Right when node.CanExpand && !node.IsExpanded:
				tree.ToggleExpandCommand.Execute(node);
				break;
			case Key.Right when node.CanExpand && node.IsExpanded:
				SelectRelative(list, tree, node, 1);
				break;
			case Key.Left when node.CanExpand && node.IsExpanded:
				tree.ToggleExpandCommand.Execute(node);
				break;
			case Key.Left when node.Parent != null:
				SelectNode(list, tree, node.Parent);
				break;
			case Key.Enter or Key.Space when node.CanExpand:
				tree.ToggleExpandCommand.Execute(node);
				break;
			default:
				return;
		}

		e.Handled = true;
	}

	/// <summary>Moves the session or group, then keeps it selected, in view, and the keyboard focus in the tree (the rows were rebuilt, so the old row is gone).</summary>
	private static async Task MoveStepAsync(ListBox list, TreeViewModel tree, TreeNodeViewModel node, int direction)
	{
		await tree.Operations!.MoveStepAsync(node, direction);

		var id = tree.SelectedNodeId;
		if (id != null && tree.FindNode(id) is { } current && tree.Rows.Contains(current))
		{
			tree.SelectedNode = current;
			list.ScrollIntoView(current);
			list.UpdateLayout();
			if (list.ItemContainerGenerator.ContainerFromItem(current) is ListBoxItem item)
			{
				item.Focus();
				return;
			}
		}

		list.Focus();
	}

	private static void SelectRelative(ListBox list, TreeViewModel tree, TreeNodeViewModel node, int offset)
	{
		var index = tree.Rows.IndexOf(node) + offset;
		if (index >= 0 && index < tree.Rows.Count)
			SelectNode(list, tree, tree.Rows[index]);
	}

	private static void SelectNode(ListBox list, TreeViewModel tree, TreeNodeViewModel target)
	{
		if (!tree.Rows.Contains(target))
			return;

		tree.SelectedNode = target;
		list.ScrollIntoView(target);
		(list.ItemContainerGenerator.ContainerFromItem(target) as ListBoxItem)?.Focus();
	}
}
