using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Views;

/// <summary>The Focus view: open items of the selected session as cards (FR.23). Pure view; everything is bound to <c>FocusViewModel</c>.</summary>
/// <remarks>Created by Claude</remarks>
public partial class FocusPanel : UserControl, IPanelSelectionAware
{
	public FocusPanel()
	{
		InitializeComponent();
		PreviewKeyDown += OnPreviewKeyDown;
		IsVisibleChanged += OnIsVisibleChanged;
	}

	/// <summary>The session pane of the session the Session view shows: the header's Delete, name, Running / Idle and star, and the Session button act on it (FR.6.23). The rest of the panel is bound to the Focus view model.</summary>
	public static readonly DependencyProperty SessionProperty = DependencyProperty.Register(nameof(Session), typeof(SessionPaneViewModel), typeof(FocusPanel), new PropertyMetadata(null));

	public SessionPaneViewModel? Session
	{
		get => (SessionPaneViewModel?)GetValue(SessionProperty);
		set => SetValue(SessionProperty, value);
	}

	/// <summary>The header's identity view (Delete, name, Running / Idle), for tests.</summary>
	public SessionIdentity HeaderIdentityView => HeaderIdentity;

	private Point _headerDown;
	private bool _headerClickArmed;

	/// <summary>The reply box's height range while its grip is dragged (FR.23.28).</summary>
	public const double MinReplyHeight = 56;

	public const double MaxReplyHeight = 600;

	/// <summary>The grip at the reply box's bottom right sets the box's height (FR.23.28); the width follows the card. Kept while the card is shown, not stored.</summary>
	private void OnReplyGripDragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
	{
		if (sender is FrameworkElement { Parent: Grid { Children: var children } } && children.OfType<TextBox>().FirstOrDefault() is { } box)
			ResizeReply(box, e.VerticalChange);
	}

	/// <summary>Grows or shrinks <paramref name="box"/> by <paramref name="delta"/>, from its current height, within <see cref="MinReplyHeight"/>..<see cref="MaxReplyHeight"/>.</summary>
	public static void ResizeReply(TextBox box, double delta)
	{
		var current = double.IsNaN(box.Height) ? box.ActualHeight : box.Height;
		box.Height = Math.Clamp(current + delta, MinReplyHeight, MaxReplyHeight);
	}

	/// <summary>FR.26.9: Ctrl+click on a url reference opens the system browser and takes the press, so the routed open does not run.</summary>
	private void OnRefDown(object sender, MouseButtonEventArgs e)
	{
		if (sender is FrameworkElement { DataContext: FocusRefViewModel reference } && (TryOpenRefInDefaultApp(reference, Keyboard.Modifiers) || TryOpenRefInSystemBrowser(reference, Keyboard.Modifiers)))
			e.Handled = true;
	}

	/// <summary>The press on a file reference with <paramref name="modifiers"/>: Ctrl+Shift opens the original in the OS default app (true, FR.26.10); anything else is the normal click (false).</summary>
	public bool TryOpenRefInDefaultApp(FocusRefViewModel reference, ModifierKeys modifiers) => new OpenDefaultGesture().TryRun(reference.OpenInDefaultAppCommand, modifiers);

	/// <summary>The press on a reference with <paramref name="modifiers"/>: Ctrl opens a url reference in the system browser (true); anything else is the normal click (false).</summary>
	public bool TryOpenRefInSystemBrowser(FocusRefViewModel reference, ModifierKeys modifiers) => new SystemBrowserGesture().TryRun(reference.OpenInSystemBrowserCommand, modifiers);

	/// <summary>
	/// A closed card's text is selectable (FR.23.25), which takes the mouse for selecting, so showing or hiding the body is a click detected here: a single
	/// press and release over the card's header (the chip row, or the id-and-title paragraph) without dragging (a drag is a selection and must not toggle).
	/// </summary>
	private void OnClosedCardDown(object sender, MouseButtonEventArgs e) =>
		PressOnClosedCard(e.GetPosition((IInputElement)sender), e.ClickCount, IsOverHeader((Border)sender, e));

	private void OnClosedCardUp(object sender, MouseButtonEventArgs e)
	{
		if (sender is FrameworkElement { DataContext: FocusItemViewModel item })
			ReleaseOnClosedCard(item, e.GetPosition((IInputElement)sender));
	}

	/// <summary>A press on a closed card (position in the card's coordinates): arms the header click only for a single press over the header.</summary>
	public void PressOnClosedCard(Point position, int clickCount, bool overHeader)
	{
		_headerDown = position;
		_headerClickArmed = clickCount == 1 && overHeader;
	}

	/// <summary>The release: toggles the body when the press was armed and the mouse did not travel (a drag is a selection and triggers nothing). True when it toggled.</summary>
	public bool ReleaseOnClosedCard(FocusItemViewModel item, Point position)
	{
		var armed = _headerClickArmed;
		_headerClickArmed = false;
		if (!armed)
			return false;

		var moved = position - _headerDown;
		if (Math.Abs(moved.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(moved.Y) > SystemParameters.MinimumVerticalDragDistance)
			return false;

		if (!item.ToggleBodyCommand.CanExecute(null))
			return false;

		item.ToggleBodyCommand.Execute(null);
		return true;
	}

	private static bool IsOverHeader(Border card, MouseButtonEventArgs e)
	{
		if (card.Child is not StackPanel panel)
			return false;

		if (panel.Children.OfType<DockPanel>().FirstOrDefault() is { } row && new Rect(row.RenderSize).Contains(e.GetPosition(row)))
			return true;

		if (panel.Children.OfType<FocusCardText>().FirstOrDefault() is { } text)
		{
			var point = e.GetPosition(text);
			// Ctrl+click on a path opens the file (FR.23.30); it must not also toggle the card.
			var onPath = (Keyboard.Modifiers & ModifierKeys.Control) != 0 && text.IsPathAt(point);
			return new Rect(text.RenderSize).Contains(point) && !onPath && text.IsHeaderAt(point);
		}

		return false;
	}

	/// <summary>The layout core selected or brought forward the Focus tab (FR.6.16): the Closed expander collapses again (FR.23.14).</summary>
	public void OnPanelSelected()
	{
		if (DataContext is FocusViewModel focus)
			focus.OnFocusSelected();
	}

	/// <summary>The panel shows when Focus is selected (its host is collapsed under Session): the Closed expander collapses again (FR.23.14).</summary>
	private void OnIsVisibleChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e)
	{
		if (e.NewValue is true && DataContext is FocusViewModel focus)
			focus.OnFocusSelected();
	}

	/// <summary>Ctrl+Enter in a reply box = "Send answers" (FR.23.15, blocked on an unticked questionnaire card, FR.23.45), through the same command as the button and under its enabling rule. Plain Enter still inserts a newline.</summary>
	private void OnPreviewKeyDown(object sender, KeyEventArgs e)
	{
		if (HandleReplyKey(e.OriginalSource, e.Key, Keyboard.Modifiers))
			e.Handled = true;
	}

	/// <summary>True when the key was Ctrl+Enter in a text box (handled, whether or not anything was sent); the send itself obeys the command's CanExecute.</summary>
	public bool HandleReplyKey(object? source, Key key, ModifierKeys modifiers)
	{
		if (source is not TextBox || !FocusSendShortcut.Matches(key, modifiers))
			return false;
		if (CardOf((DependencyObject)source) is { IsAwaitingReady: true })
			return true;   // FR.23.45: nothing is sent from the boxes of an unticked card
		if (DataContext is FocusViewModel { SendAnswersCommand: var command } && command.CanExecute(null))
			command.Execute(null);
		return true;
	}

	/// <summary>The card a text box belongs to: the nearest item view model up the tree (a question's box has the question as its own data context).</summary>
	private static FocusItemViewModel? CardOf(DependencyObject? element)
	{
		for (; element != null; element = VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element))
			if (element is FrameworkElement { DataContext: FocusItemViewModel item })
				return item;

		return null;
	}
}
