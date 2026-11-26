using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using TessynDesktop.WPF.Services;

namespace TessynDesktop.WPF.Views;

/// <summary>
/// The WPF side of the Focus guard (FR.6.26): tells <see cref="FocusGuardController"/> whether a guarded input (<see cref="FocusGuardInput"/>) has the keyboard focus,
/// when Tessyn's windows are activated, and when the main window is minimised or closed (the user's own switch); and carries out <see cref="IFocusGuardUi"/>.
/// The window losing the foreground is not a focus move (FR.6.26.2): only a move to another element, or a focus that vanished while Tessyn is active, clears the flag.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class FocusGuardWpfBinder : IFocusGuardUi
{
	private const int WmSysCommand = 0x0112;
	private const int ScCommandMask = 0xFFF0;
	private const int ScMinimize = 0xF020;
	private const int ScClose = 0xF060;

	private readonly Dispatcher _dispatcher;
	private FocusGuardController? _controller;
	private WeakReference<UIElement>? _guarded;

	public FocusGuardWpfBinder(Dispatcher dispatcher) => _dispatcher = dispatcher;

	/// <summary>Starts feeding <paramref name="controller"/>; call once on the UI thread with the main window.</summary>
	public void Attach(FocusGuardController controller, Window mainWindow)
	{
		if (_controller != null)
			return;

		_controller = controller;
		EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnGotKeyboardFocus), true);
		EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnLostKeyboardFocus), true);
		var application = Application.Current;
		if (application != null)
		{
			application.Activated += (_, _) => controller.OnActivationChanged();
			application.Deactivated += (_, _) => controller.OnActivationChanged();
		}

		if (mainWindow.IsLoaded)
			HookSystemCommands(mainWindow);
		else
			mainWindow.SourceInitialized += (_, _) => HookSystemCommands(mainWindow);

		if (Keyboard.FocusedElement is UIElement focused)
			Track(focused);
	}

	public void Post(Action action) => _dispatcher.BeginInvoke(action);

	public void Defer(Action action) => _dispatcher.BeginInvoke(DispatcherPriority.Background, action);

	public void RestoreFocus()
	{
		if (_guarded == null || !_guarded.TryGetTarget(out var element) || !element.IsVisible)
			return;

		if (!element.IsKeyboardFocused)
			Keyboard.Focus(element);
	}

	private void OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
	{
		if (!ReferenceEquals(sender, e.NewFocus) || e.NewFocus is not UIElement element)
			return;   // the class handler runs for every element on the route; act once, for the element that got the focus

		Track(element);
	}

	private void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
	{
		if (!ReferenceEquals(sender, e.OldFocus) || e.NewFocus != null)
			return;

		// The focus went nowhere: the window lost the foreground (not a move, the guard keeps its state) or the focused element vanished while Tessyn stays active.
		_dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
		{
			if (Keyboard.FocusedElement == null && Application.Current?.Windows.OfType<Window>().Any(w => w.IsActive) == true)
				_controller?.SetGuardedInputFocused(false);
		});
	}

	private void Track(UIElement element)
	{
		var guarded = FocusGuardInput.GetIsGuarded(element);
		if (guarded)
			_guarded = new WeakReference<UIElement>(element);
		_controller?.SetGuardedInputFocused(guarded);
	}

	private void HookSystemCommands(Window window) =>
		HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.AddHook(OnWindowMessage);

	/// <summary>FR.6.26.5: minimising or closing the main window puts another window in front by the user's own choice.</summary>
	private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
	{
		if (msg == WmSysCommand && ((int)wParam.ToInt64() & ScCommandMask) is ScMinimize or ScClose)
			_controller?.NoteOwnSwitch();

		return IntPtr.Zero;
	}
}
