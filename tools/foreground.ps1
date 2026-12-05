<#
  Brings a running program's window to the front (or minimizes it), for the auto-profile e2e checks.
    powershell -File tools\foreground.ps1 -Process obs64            # to front; prints True when it is in front
    powershell -File tools\foreground.ps1 -Process obs64 -Minimize  # minimize again
    powershell -File tools\foreground.ps1 -Process obs64 -IsMinimized
    powershell -File tools\foreground.ps1 -Process obs64 -RestoreQuietly  # un-minimize without taking the focus
#>
param([Parameter(Mandatory)][string]$Process, [switch]$Minimize, [switch]$IsMinimized, [switch]$RestoreQuietly)

Add-Type -Namespace K -Name W -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
[DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
[DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
'@

$p = Get-Process $Process -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) { 'not-running'; exit 1 }
$h = $p.MainWindowHandle
if ($IsMinimized) { [K.W]::IsIconic($h); exit 0 }
if ($RestoreQuietly) { [K.W]::ShowWindow($h, 4) | Out-Null; 'restored'; exit 0 }   # SW_SHOWNOACTIVATE: back in its window, focus untouched
if ($Minimize) {
    [K.W]::ShowWindow($h, 6) | Out-Null   # SW_MINIMIZE
    # Hand the front to the taskbar (explorer), like a real desktop does; otherwise nothing takes it and the PC never sees OBS leave.
    [K.W]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero); [K.W]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
    [K.W]::SetForegroundWindow([K.W]::FindWindow("Shell_TrayWnd", $null)) | Out-Null
    "minimized"; exit 0
}
if ([K.W]::IsIconic($h)) { [K.W]::ShowWindow($h, 9) | Out-Null }               # SW_RESTORE
# Windows only lets the program that has the last input take the front; a tap of Alt counts as input.
[K.W]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero); [K.W]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
[K.W]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 200
[K.W]::GetForegroundWindow() -eq $h
