namespace TessynDesktop.WPF.Services;

/// <summary>One key event seen by the Focus guard's keyboard hook (FR.6.26.6); enough to replay it with <c>SendInput</c>.</summary>
/// <param name="VirtualKey">The virtual-key code.</param>
/// <param name="ScanCode">The hardware scan code.</param>
/// <param name="Extended">An extended key (right Ctrl/Alt, arrows, ...).</param>
/// <param name="IsUp">A key release.</param>
/// <param name="Injected">Synthesised by a program, not typed.</param>
/// <param name="CtrlDown">Ctrl was held when the key went down (for Ctrl+Esc).</param>
/// <remarks>Created by Claude</remarks>
public readonly record struct FocusGuardKey(int VirtualKey, int ScanCode, bool Extended, bool IsUp, bool Injected, bool CtrlDown);
