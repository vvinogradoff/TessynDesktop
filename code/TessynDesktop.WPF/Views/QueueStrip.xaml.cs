using System.Windows.Controls;
using System.Windows.Input;

namespace TessynDesktop.WPF.Views;

/// <summary>The queue strip of the session pane (FR.12.40); its DataContext is the <c>SessionPaneViewModel</c>.</summary>
/// <remarks>Created by Claude</remarks>
public partial class QueueStrip : UserControl
{
	public QueueStrip()
	{
		InitializeComponent();
	}

	/// <summary>Brings the strip into sight and gives its first button the keyboard focus.</summary>
	public void Reveal()
	{
		BringIntoView();
		Rows.ScrollToTop();
		QueuedList.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
	}
}
