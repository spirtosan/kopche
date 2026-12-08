using System.Runtime.InteropServices;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;

namespace Kopche.Platform.Windows;

/// <summary>
/// M32: keys held down for a game (push-to-talk) with SendInput: a key down now, the key up later. While Kopche holds
/// a key, a low-level keyboard hook (on its own small thread with a message loop) watches for the person letting go of
/// that same key on the real keyboard (not one sent by a program), so the game's push-to-talk can be pressed again.
/// The hook is only there while a key is held; it only looks at key-up of the held keys and never stops a key.
/// Games forget held keys when one of their menus opens or closes (Fortnite: Esc menu, closing the inventory) and only
/// notice a new press after a release (a repeated key-down does nothing; tried). So the held keys are refreshed (let go
/// for <see cref="GapMs"/>, pressed again) shortly after a menu change: after the person lets go of Esc, or when the
/// mouse pointer appears / disappears (menus show it, play hides it; this also catches menus closed with a click).
/// Not on a timer: each refresh is a new push-to-talk press, and the game may play its "talk" sound for it.
/// The game is in front whenever a key is held.
/// </summary>
public sealed class HeldKeys : IHeldKeys, IDisposable
{
    private const int WhKeyboardLl = 13;
    private const uint WmKeyUp = 0x0101, WmSysKeyUp = 0x0105, LlkhfInjected = 0x10, WmQuit = 0x0012, WmApp = 0x8000;
    private static readonly IntPtr Mark = new(0x4B4F5043); // "KOPC" in dwExtraInfo: Kopche's own key events

    private readonly ILogger<HeldKeys> _log;
    private readonly Lock _gate = new();
    private readonly Dictionary<ushort, string> _held = []; // vk → the name the caller used
    private readonly HookProc _proc; // kept alive: Windows holds only a raw pointer to it
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;
    private readonly ManualResetEventSlim _ready = new();
    internal const int GapMs = 15, SettleMs = 300, PointerPollMs = 150;
    private const uint VkEscape = 0x1B;
    private Timer? _pointerWatch;   // while a key is held: watches the mouse pointer
    private Timer? _refreshSoon;    // one refresh, a moment after a menu change (several changes = one refresh)
    private string? _pointer;       // last pointer state seen
    private string _refreshReason = "";

    public HeldKeys(ILogger<HeldKeys> log)
    {
        _log = log;
        _proc = OnKey;
    }

    public event Action<string>? ReleasedByHand;

    /// <summary>One plain key (no Ctrl / Shift / Alt / Win): holding a modifier would change every other key press.</summary>
    internal static ushort Parse(string key)
    {
        var keys = InputService.ParseCombo(key);
        if (keys.Count != 1)
            throw new ActionException("params.invalid", $"'key': \"{key}\" must be one key, like Pause or F7 (no combination)");
        if (keys[0] is 0x10 or 0x11 or 0x12 or 0x5B)
            throw new ActionException("params.invalid", $"'key': \"{key}\" can't be Ctrl, Shift, Alt or Win (it would change every other key)");
        return keys[0];
    }

    public void Check(string key) => Parse(key);

    public void Down(string key)
    {
        var vk = Parse(key);
        lock (_gate)
        {
            Send(vk, up: false);
            if (_held.TryAdd(vk, key) && _held.Count == 1)
            {
                StartHook();
                _pointer = PointerState();
                _pointerWatch ??= new Timer(_ => WatchPointer(), null, PointerPollMs, PointerPollMs);
            }
        }
        _log.LogInformation("Key held: {Key}", key);
    }

    public void Up(string key)
    {
        var vk = Parse(key);
        lock (_gate)
        {
            Send(vk, up: true);
            if (_held.Remove(vk) && _held.Count == 0)
            {
                StopHook();
                StopWatching();
            }
        }
        _log.LogInformation("Key let go: {Key}", key);
    }

    private void StopWatching()
    {
        _pointerWatch?.Dispose();
        _pointerWatch = null;
        _refreshSoon?.Dispose();
        _refreshSoon = null;
    }

    /// <summary>A menu opened or closed: refresh once things settle (a later change moves the refresh on).</summary>
    private void RefreshSoon(string reason)
    {
        lock (_gate)
        {
            if (_held.Count == 0) return;
            _refreshReason = reason;
            _refreshSoon ??= new Timer(_ => Refresh(), null, Timeout.Infinite, Timeout.Infinite);
            _refreshSoon.Change(SettleMs, Timeout.Infinite);
        }
    }

    private void WatchPointer()
    {
        var now = PointerState();
        string? before;
        lock (_gate) { before = _pointer; _pointer = now; }
        if (before != null && now != before) RefreshSoon($"pointer {before} -> {now}");
    }

    /// <summary>"shown" / "hidden", plus "+held in" when the pointer is kept inside a window (games do that in play).</summary>
    private static string PointerState()
    {
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        var shown = GetCursorInfo(ref ci) && (ci.flags & 1) != 0 && ci.hCursor != IntPtr.Zero;
        var clipped = GetClipCursor(out var clip) &&
            (clip.Left > GetSystemMetrics(76) || clip.Top > GetSystemMetrics(77) ||
             clip.Right < GetSystemMetrics(76) + GetSystemMetrics(78) || clip.Bottom < GetSystemMetrics(77) + GetSystemMetrics(79));
        return (shown ? "shown" : "hidden") + (clipped ? "+held in" : "");
    }

    /// <summary>Lets go of the held keys for a moment and presses them again. Under the same lock as <see cref="Up"/>,
    /// so a key that was just let go is never pressed again. Our own key-ups carry <see cref="Mark"/>, so the hook
    /// doesn't take them for the person's hand.</summary>
    private void Refresh()
    {
        lock (_gate)
        {
            if (_held.Count == 0) return;
            _log.LogInformation("Held keys refreshed after {Reason}", _refreshReason);
            var keys = _held.Keys.ToList();
            try
            {
                foreach (var vk in keys) Send(vk, up: true);
                Thread.Sleep(GapMs);
            }
            catch { } // an admin window in front for a moment: press again below, the next round tries again
            foreach (var vk in keys)
            {
                try { Send(vk, up: false); } catch { }
            }
        }
    }

    // ---------- the hook (only while a key is held) ----------

    private void StartHook()
    {
        if (_thread == null)
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "Kopche held keys" };
            _thread.Start();
            _ready.Wait(2000);
        }
        if (_threadId != 0) PostThreadMessage(_threadId, WmApp + 1, IntPtr.Zero, IntPtr.Zero);
    }

    private void StopHook()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WmApp + 2, IntPtr.Zero, IntPtr.Zero);
    }

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0); // makes the thread's message queue before anyone posts to it
        _ready.Set();
        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == WmApp + 1 && _hook == IntPtr.Zero)
            {
                _hook = SetWindowsHookEx(WhKeyboardLl, _proc, GetModuleHandle(null), 0);
                if (_hook == IntPtr.Zero) _log.LogWarning("Keyboard hook failed: a hand press of the push-to-talk key won't be noticed");
            }
            else if (msg.message == WmApp + 2 && _hook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            }
            else DispatchMessage(ref msg);
        }
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
    }

    private IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && (uint)wParam is WmKeyUp or WmSysKeyUp)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if ((k.flags & LlkhfInjected) == 0 && k.dwExtraInfo != Mark)
            {
                string? name;
                lock (_gate) name = _held.GetValueOrDefault((ushort)k.vkCode);
                // Never work inside the hook (Windows drops slow hooks): tell the others on a pool thread.
                if (name != null) ThreadPool.QueueUserWorkItem(_ => ReleasedByHand?.Invoke(name));
                else if (k.vkCode == VkEscape) ThreadPool.QueueUserWorkItem(_ => RefreshSoon("Esc")); // a game menu opens / closes
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    // ---------- SendInput ----------

    private static void Send(ushort vk, bool up)
    {
        var input = new INPUT
        {
            type = 1,
            u = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    wScan = (ushort)MapVirtualKey(vk, 0),
                    dwFlags = (up ? 0x0002u : 0) | (Extended(vk) ? 0x0001u : 0),
                    dwExtraInfo = Mark,
                },
            },
        };
        if (SendInput(1, [input], Marshal.SizeOf<INPUT>()) != 1)
            throw new ActionException("internal", "Windows blocked the key press (is the game running as administrator?)");
    }

    private static bool Extended(ushort vk) => vk is >= 0x21 and <= 0x2E or 0x5B or 0x5D or 0x90 or >= 0xAD and <= 0xB3;

    public void Dispose()
    {
        lock (_gate)
        {
            StopWatching();
            foreach (var vk in _held.Keys) { try { Send(vk, up: true); } catch { } } // never leave a key stuck
            _held.Clear();
        }
        if (_threadId != 0) PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode; public uint scanCode; public uint flags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO { public int cbSize; public uint flags; public IntPtr hCursor; public int x; public int y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public int x; public int y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion u; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion { [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public MOUSEINPUT mi; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] private static extern bool GetClipCursor(out RECT rect);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
