using System.Diagnostics;
using System.Runtime.InteropServices;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;

namespace Kopche.Platform.Windows;

/// <summary>
/// Which program is in front. Event-driven (docs/architecture.md: no fast timers): Windows calls us on every
/// foreground change via <c>SetWinEventHook(EVENT_SYSTEM_FOREGROUND)</c>, on a small thread with its own message loop.
/// <see cref="Changed"/> is raised only when the program changes — another window of the same program is not a change.
/// </summary>
public sealed class ForegroundWatcher : IForegroundWatcher, IDisposable
{
    private const uint EventSystemForeground = 3, WineventOutOfContext = 0, WmQuit = 0x0012;

    private readonly ILogger<ForegroundWatcher> _log;
    private readonly WinEventProc _proc; // kept alive: Windows holds only a raw pointer to it
    private readonly Thread _thread;
    private uint _threadId;
    private uint _lastPid;
    private volatile string? _current;

    public ForegroundWatcher(ILogger<ForegroundWatcher> log)
    {
        _log = log;
        _proc = (_, _, hwnd, _, _, _, _) => Update(hwnd);
        _recheck = () => Update(GetForegroundWindow());
        _thread = new Thread(Run) { IsBackground = true, Name = "Kopche foreground" };
        _thread.Start();
    }

    public string? Current => _current;
    public event Action? Changed;

    private static int _quiet;
    private static Action? _recheck;

    /// <summary>
    /// While Kopche itself briefly brings a window to the front (the Settings page for the camera switch), foreground
    /// changes are ignored; they stay ignored for <paramref name="after"/> once it is closed, while Windows hands the
    /// front back. The program that was in front before is still "current", so its coming back is no change either.
    /// </summary>
    internal static IDisposable Quiet(TimeSpan after)
    {
        Interlocked.Increment(ref _quiet);
        return new QuietScope(after);
    }

    private sealed class QuietScope(TimeSpan after) : IDisposable
    {
        private int _done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
                _ = Task.Delay(after).ContinueWith(_ =>
                {
                    // Someone really changed programs meanwhile? Look once more, now that we listen again.
                    if (Interlocked.Decrement(ref _quiet) == 0) _recheck?.Invoke();
                }, TaskScheduler.Default);
        }
    }

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        var hook = SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero, _proc, 0, 0, WineventOutOfContext);
        if (hook == IntPtr.Zero) { _log.LogWarning("Foreground hook failed; auto profile is off"); return; }
        Update(GetForegroundWindow()); // the program already in front at start
        // Safety net: Windows does not announce every change (seen 2026-12-10: a window brought to the front by another
        // program, the taskbar taking the front). A look once a second catches those; unchanged = nothing happens.
        using var poll = new Timer(_ => Update(GetForegroundWindow()), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0) DispatchMessage(ref msg);
        UnhookWinEvent(hook);
    }

    private void Update(IntPtr hwnd)
    {
        lock (_proc) UpdateLocked(hwnd);
    }

    private void UpdateLocked(IntPtr hwnd)
    {
        try
        {
            if (Volatile.Read(ref _quiet) > 0) return; // _lastPid stays: the same program coming back is no change
            uint pid = 0;
            if (hwnd != IntPtr.Zero) GetWindowThreadProcessId(hwnd, out pid);
            if (pid == _lastPid) return;
            _lastPid = pid;
            var name = pid == 0 ? null : NameOf(pid);
            if (string.Equals(name, _current, StringComparison.OrdinalIgnoreCase)) return;
            _current = name;
            _log.LogDebug("Foreground: {Process}", name ?? "(none)");
            try { Changed?.Invoke(); }
            catch (Exception e) { _log.LogWarning(e, "Foreground change handler failed ({Process})", name); }
        }
        catch (Exception e) { _log.LogDebug("Foreground check failed: {Msg}", e.Message); }
    }

    private static string? NameOf(uint pid)
    {
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName + ".exe";
        }
        catch { return null; } // exited in between, or not visible to us
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
    }

    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public int x; public int y; }

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
}
