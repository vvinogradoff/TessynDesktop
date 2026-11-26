using System.Windows;

namespace TessynDesktop.WPF.Views;

/// <summary>
/// Marks a text box as a guarded input of the Focus guard (FR.6.26.1): the Session view's input box and the Focus panel's answer boxes.
/// <c>v:FocusGuardInput.IsGuarded="True"</c> in XAML.
/// </summary>
/// <remarks>Created by Claude</remarks>
public static class FocusGuardInput
{
	public static readonly DependencyProperty IsGuardedProperty = DependencyProperty.RegisterAttached(
		"IsGuarded", typeof(bool), typeof(FocusGuardInput), new PropertyMetadata(false));

	public static bool GetIsGuarded(DependencyObject element) => (bool)element.GetValue(IsGuardedProperty);

	public static void SetIsGuarded(DependencyObject element, bool value) => element.SetValue(IsGuardedProperty, value);
}
