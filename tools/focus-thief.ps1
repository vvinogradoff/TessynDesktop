<#
.SYNOPSIS
    Brings a Notepad window to the front after a delay, the way focus-stealing apps do, to check the Focus guard by hand (FR.6.26; TC.DS.88 to TC.DS.90).

.DESCRIPTION
    Start it, switch to Tessyn, click into the input box (or a Focus answer box) and keep typing. After -DelaySeconds the script tries to take
    the foreground with the chosen method(s), one attempt per method, -GapSeconds apart. Afterwards it prints which window is in front.
    Expected with the guard on: Tessyn stays (or is back at once), every typed character is in Tessyn and none in Notepad; one
    "Focus guard: ... took the foreground" line per attempt in the WPF log.

    For TC.DS.90 run this script from an elevated PowerShell: the Notepad it starts is elevated too, and Tessyn must not fight it (it only logs).

.PARAMETER Method
    Plain   - SetForegroundWindow only (stopped by the foreground lock, layer 1).
    Attach  - AttachThreadInput to the foreground thread, then SetForegroundWindow (gets around the lock; taken back, layer 2).
    Alt     - an injected Alt press, then SetForegroundWindow (gets around the lock; the injected Alt must not count as the user's switch).
    All     - the three, in this order.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\focus-thief.ps1 -Method All -DelaySeconds 5
#>
param(
    [ValidateSet('Plain', 'Attach', 'Alt', 'All')]
    [string]$Method = 'All',
    [int]$DelaySeconds = 3,
    [int]$GapSeconds = 3
)

$ErrorActionPreference = 'Stop'

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class FocusThief
{
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint attach, uint attachTo, bool doAttach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);

    public static string Describe(IntPtr hwnd)
    {
        var text = new StringBuilder(256);
        GetWindowText(hwnd, text, text.Capacity);
        uint pid;
        GetWindowThreadProcessId(hwnd, out pid);
        string name;
        try { name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { name = "?"; }
        return name + " \"" + text + "\"";
    }

    public static bool Plain(IntPtr hwnd) { return SetForegroundWindow(hwnd); }

    public static bool Attach(IntPtr hwnd)
    {
        uint ignored;
        var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out ignored);
        var own = GetCurrentThreadId();
        var attached = foregroundThread != own && AttachThreadInput(own, foregroundThread, true);
        try { return SetForegroundWindow(hwnd); }
        finally { if (attached) AttachThreadInput(own, foregroundThread, false); }
    }

    public static bool Alt(IntPtr hwnd)
    {
        const byte VkMenu = 0x12;
        const uint KeyUp = 0x0002;
        keybd_event(VkMenu, 0, 0, UIntPtr.Zero);
        keybd_event(VkMenu, 0, KeyUp, UIntPtr.Zero);
        return SetForegroundWindow(hwnd);
    }
}
'@

$before = @(Get-Process -Name Notepad -ErrorAction SilentlyContinue | ForEach-Object Id)
Start-Process notepad.exe
$window = [IntPtr]::Zero
for ($i = 0; $i -lt 50 -and $window -eq [IntPtr]::Zero; $i++) {
    Start-Sleep -Milliseconds 200
    $new = Get-Process -Name Notepad -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 -and $before -notcontains $_.Id } | Select-Object -First 1
    if ($new) { $window = $new.MainWindowHandle }
}
if ($window -eq [IntPtr]::Zero) { throw 'No new Notepad window appeared.' }

$minimize = 6
[FocusThief]::ShowWindow($window, $minimize) | Out-Null
Write-Host "Notepad is ready (minimised). Switch to Tessyn and type; the first attempt comes in $DelaySeconds s."
Start-Sleep -Seconds $DelaySeconds

$methods = if ($Method -eq 'All') { @('Plain', 'Attach', 'Alt') } else { @($Method) }
$restore = 9
foreach ($m in $methods) {
    $front = [FocusThief]::Describe([FocusThief]::GetForegroundWindow())
    [FocusThief]::ShowWindow($window, $restore) | Out-Null
    $result = switch ($m) {
        'Plain' { [FocusThief]::Plain($window) }
        'Attach' { [FocusThief]::Attach($window) }
        'Alt' { [FocusThief]::Alt($window) }
    }
    Start-Sleep -Milliseconds 700
    $after = [FocusThief]::Describe([FocusThief]::GetForegroundWindow())
    Write-Host ("{0,-6} SetForegroundWindow returned {1}; in front before: {2}; 0.7 s after: {3}" -f $m, $result, $front, $after)
    [FocusThief]::ShowWindow($window, $minimize) | Out-Null
    Start-Sleep -Seconds $GapSeconds
}

Write-Host 'Done. Close the Notepad window without saving; check the WPF log for the "Focus guard:" lines.'
