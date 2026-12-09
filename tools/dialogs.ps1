<#
.SYNOPSIS
  Helpers for Kopche's own Windows dialogs (tray dialogs: TaskDialog / MessageBox), dot-sourced by e2e.ps1 and
  guide-shots.ps1. Windows PowerShell 5.1 compatible. Uses UI Automation: buttons are pressed by their text, the way
  a person would, and the dialog's picture is taken with PrintWindow (works when the window is covered too).
#>
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
if (-not ('KopcheWin' -as [type])) {
    Add-Type -ReferencedAssemblies System.Drawing @'
using System;
using System.Drawing;
using System.Runtime.InteropServices;
public static class KopcheWin {
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    // The whole window (PrintWindow, full content), cut to the visible frame (no invisible resize border).
    public static void Save(IntPtr h, string path) {
        RECT w; GetWindowRect(h, out w);
        RECT f; if (DwmGetWindowAttribute(h, 9, out f, Marshal.SizeOf(typeof(RECT))) != 0) f = w;
        using (var all = new Bitmap(w.R - w.L, w.B - w.T)) {
            using (var g = Graphics.FromImage(all)) { var dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc); }
            var crop = new Rectangle(f.L - w.L, f.T - w.T, f.R - f.L, f.B - f.T);
            using (var pic = all.Clone(crop, all.PixelFormat)) pic.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }
}
'@
}

# The top dialog window of a process whose title is $title (Kopche's dialogs are all titled "Kopche").
function Get-ProcessDialog([int]$processId, [string]$title = 'Kopche') {
    $root = [Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object Windows.Automation.AndCondition(
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty, $processId)),
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, $title)))
    $root.FindFirst([Windows.Automation.TreeScope]::Children, $cond)
}
# All text in a dialog (heading, text, button names), one string.
function Get-DialogText($dialog) {
    $all = $dialog.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)
    (@($all | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join ' | ')
}
# Presses the button whose text is $name (the "&" of an access key is ignored).
function Invoke-DialogButton($dialog, [string]$name) {
    $cond = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Button)
    $b = @($dialog.FindAll([Windows.Automation.TreeScope]::Descendants, $cond)) | Where-Object { ($_.Current.Name -replace '&', '') -eq $name } | Select-Object -First 1
    if (-not $b) { return $false }
    $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $true
}
function Save-DialogPicture($dialog, [string]$path) {
    [KopcheWin]::Save([IntPtr]$dialog.Current.NativeWindowHandle, $path)
}
# Closes a dialog like its × button (works in every language, unlike a "Cancel" button text).
function Close-Dialog($dialog) {
    try { $dialog.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close(); $true } catch { $false }
}
