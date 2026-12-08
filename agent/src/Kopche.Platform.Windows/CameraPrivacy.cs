using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Kopche.Platform.Windows;

/// <summary>
/// Windows' camera switch for this user ("Let apps access your camera").
/// <para>
/// Reading is easy: Settings keeps the switch in the registry (ConsentStore\webcam, "Allow" / "Deny"). Writing that
/// value does nothing, though (tested on Windows 11: Windows' camera service ignores it, programs still get frames).
/// Only the Settings page itself flips it for real, so Kopche opens the page, moves its window off the screen, presses
/// the switch through UI Automation and closes the page again (about 2 s; the window may flash briefly). A Settings
/// window the person had open already is left open and where it was.
/// </para>
/// </summary>
public sealed class CameraPrivacy : ICameraPrivacy, IDisposable
{
    private const string UserKey = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";
    private const string ToggleId = "SystemSettings_CapabilityAccess_Camera_UserGlobal_ToggleSwitch";
    private readonly ILogger _log;
    private readonly Timer _watch;
    private readonly SemaphoreSlim _busy = new(1, 1);
    private bool? _last;
    private bool _lastPc;

    public event Action? Changed;

    public CameraPrivacy(ILogger<CameraPrivacy> log)
    {
        _log = log;
        (_last, _lastPc) = (Allowed, BlockedForPc);
        // Someone may flip it by hand in Settings: look every 2 s (two registry reads).
        _watch = new Timer(_ => Check(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    private static string? Read(RegistryKey hive)
    {
        try { using var k = hive.OpenSubKey(UserKey); return k?.GetValue("Value") as string; }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return null; }
    }

    public bool BlockedForPc => string.Equals(Read(Registry.LocalMachine), "Deny", StringComparison.OrdinalIgnoreCase);

    public bool? Allowed
    {
        get
        {
            var user = Read(Registry.CurrentUser);
            if (user == null) return null;
            return !BlockedForPc && !string.Equals(user, "Deny", StringComparison.OrdinalIgnoreCase);
        }
    }

    private bool UserAllowed => !string.Equals(Read(Registry.CurrentUser), "Deny", StringComparison.OrdinalIgnoreCase);

    private void Check()
    {
        var (now, pc) = (Allowed, BlockedForPc);
        if (now == _last && pc == _lastPc) return;
        (_last, _lastPc) = (now, pc);
        Changed?.Invoke();
    }

    public async Task SetAsync(bool allow, CancellationToken ct)
    {
        if (allow && BlockedForPc)
            throw new ActionException("system.camera-pc-off", "Camera access is off for the whole PC: turn it on in Settings → Privacy & security → Camera");
        if (UserAllowed == allow) return;
        await _busy.WaitAsync(ct);
        try
        {
            if (UserAllowed == allow) return;
            await Task.Run(() => FlipInSettings(allow, ct), ct);
            var until = DateTime.UtcNow.AddSeconds(3);
            while (UserAllowed != allow && DateTime.UtcNow < until) await Task.Delay(100, ct);
            if (UserAllowed != allow) throw new ActionException("system.camera-failed", "Windows did not change the camera switch");
        }
        finally
        {
            _busy.Release();
            Check();
        }
    }

    /// <summary>Opens Settings at the camera page, presses the user switch, closes the page (if Kopche opened it).</summary>
    private void FlipInSettings(bool allow, CancellationToken ct)
    {
        // An open Settings window (the process alone says nothing: Windows keeps it after the window closes).
        var wasOpen = FindSettingsWindow() != null;
        // Our own Settings flash is not "another program in front": the deck must not change tabs because of it.
        using var quiet = ForegroundWatcher.Quiet(TimeSpan.FromSeconds(1));
        Process.Start(new ProcessStartInfo("ms-settings:privacy-webcam") { UseShellExecute = true })?.Dispose();
        var until = DateTime.UtcNow.AddSeconds(10);
        AutomationElement? window = null, toggle = null;
        var moved = false;
        while (toggle == null && DateTime.UtcNow < until)
        {
            ct.ThrowIfCancellationRequested();
            Thread.Sleep(50);
            window ??= FindSettingsWindow();
            if (window == null) continue;
            if (!wasOpen && !moved)
            {
                // Off the screen at once, so it doesn't cover the game or show up on stream.
                var h = new IntPtr(window.Current.NativeWindowHandle);
                ShowWindow(h, 1 /* SW_SHOWNORMAL: not maximized, so it can move */);
                SetWindowPos(h, IntPtr.Zero, -20000, -20000, 900, 700, 0x0014 /* NOZORDER | NOACTIVATE */);
                moved = true;
            }
            try { toggle = window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, ToggleId)); }
            catch (ElementNotAvailableException) { window = null; }
        }
        try
        {
            if (toggle == null) throw new ActionException("system.camera-failed", "the camera switch was not found in Windows Settings");
            var pattern = (TogglePattern)toggle.GetCurrentPattern(TogglePattern.Pattern);
            var on = pattern.Current.ToggleState == ToggleState.On;
            if (on != allow) pattern.Toggle();
            // Wait until Windows took it (the registry follows the switch).
            var done = DateTime.UtcNow.AddSeconds(3);
            while (UserAllowed != allow && DateTime.UtcNow < done) Thread.Sleep(100);
            _log.LogInformation("Camera for all apps: {State} (via Settings)", allow ? "on" : "off");
        }
        catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException)
        {
            throw new ActionException("system.camera-failed", $"could not press the camera switch in Windows Settings: {e.Message}");
        }
        finally
        {
            if (!wasOpen && window != null)
                try { ((WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern)).Close(); }
                catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException) { }
        }
    }

    /// <summary>The Settings app's frame window: a top-level window whose content belongs to SystemSettings.exe (any language).</summary>
    private static AutomationElement? FindSettingsWindow()
    {
        var pids = Process.GetProcessesByName("SystemSettings").Select(p => { using (p) return p.Id; }).ToHashSet();
        if (pids.Count == 0) return null;
        var frames = AutomationElement.RootElement.FindAll(TreeScope.Children,
            new PropertyCondition(AutomationElement.ClassNameProperty, "ApplicationFrameWindow"));
        foreach (AutomationElement f in frames)
        {
            try
            {
                var core = f.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "Windows.UI.Core.CoreWindow"));
                if (core != null && pids.Contains(core.Current.ProcessId)) return f;
            }
            catch (ElementNotAvailableException) { }
        }
        return null;
    }

    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    public void Dispose() => _watch.Dispose();
}
