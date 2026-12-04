using System;
using System.Windows.Forms;
using Serilog;

namespace TessynDesktop.Services;

/// <summary>
/// <see cref="ISessionEndSignal"/> over a hidden top-level window (FR.36.1). Windows sends WM_QUERYENDSESSION and WM_ENDSESSION to top-level windows
/// before it ends the processes of a logoff or shutdown; a message-only window (parent HWND_MESSAGE) does not receive them, so this is a regular, never
/// shown, window with no parent. Created on the UI thread before <c>Application.Run</c>, so its messages are pumped by the host's message loop.
/// <c>SystemEvents.SessionEnded</c> is not used: it is raised on another thread and in no fixed order against the death of the daemon's children.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class SessionEndWindow : NativeWindow, ISessionEndSignal, IDisposable
{
	private const int WmQueryEndSession = 0x0011;
	private const int WmEndSession = 0x0016;

	public event Action? QueryEndSession;
	public event Action? EndSessionCancelled;
	public event Action? SessionEnded;

	public SessionEndWindow()
	{
		// No parent and no WS_VISIBLE: a top-level window that is never shown.
		CreateHandle(new CreateParams { Caption = "Tessyn session end", ClassName = null, Style = 0, ExStyle = 0 });
	}

	protected override void WndProc(ref Message m)
	{
		switch (m.Msg)
		{
			case WmQueryEndSession:
				Raise(QueryEndSession);
				m.Result = (IntPtr)1; // TRUE: this window never vetoes the shutdown
				return;

			case WmEndSession:
				Raise(m.WParam != IntPtr.Zero ? SessionEnded : EndSessionCancelled);
				m.Result = IntPtr.Zero;
				return;
		}

		base.WndProc(ref m);
	}

	private static void Raise(Action? handlers)
	{
		try
		{
			handlers?.Invoke();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "A session-end handler failed");
		}
	}

	public void Dispose()
	{
		if (Handle != IntPtr.Zero)
			DestroyHandle();
	}
}
