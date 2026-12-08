using System.ComponentModel;
using System.Runtime.InteropServices;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;

namespace Kopche.Platform.Windows;

/// <summary>Keys and typing via SendInput (they go to the focused window), clipboard via the Win32 clipboard.</summary>
public sealed class InputService(ILogger<InputService> log) : IInputService
{
    public async Task SendKeysAsync(string combo, int holdMs, CancellationToken ct)
    {
        var keys = ParseCombo(combo);
        foreach (var k in keys) Send(Key(k, up: false));
        try { if (holdMs > 0) await Task.Delay(holdMs, ct); }
        finally { for (var i = keys.Count - 1; i >= 0; i--) Send(Key(keys[i], up: true)); } // never leave a key stuck
        log.LogInformation("Keys sent: {Combo}", combo);
    }

    public async Task TypeTextAsync(string text, int delayMs, CancellationToken ct)
    {
        foreach (var ch in text.Replace("\r\n", "\n"))
        {
            ct.ThrowIfCancellationRequested();
            if (ch == '\n') { Send(Key(0x0D, false)); Send(Key(0x0D, true)); }
            else { Send(Unicode(ch, false)); Send(Unicode(ch, true)); }
            if (delayMs > 0) await Task.Delay(delayMs, ct);
        }
    }

    public void SetClipboard(string text)
    {
        // The clipboard may be held by another app for a moment: retry briefly.
        for (var attempt = 0; ; attempt++)
        {
            if (OpenClipboard(IntPtr.Zero)) break;
            if (attempt >= 10) throw new ActionException("internal", "the clipboard is busy");
            Thread.Sleep(20);
        }
        try
        {
            EmptyClipboard();
            var bytes = (text.Length + 1) * 2;
            var h = GlobalAlloc(0x0002 /* GMEM_MOVEABLE */, (UIntPtr)bytes);
            if (h == IntPtr.Zero) throw new Win32Exception();
            var p = GlobalLock(h);
            Marshal.Copy(text.ToCharArray(), 0, p, text.Length);
            Marshal.WriteInt16(p, text.Length * 2, 0);
            GlobalUnlock(h);
            if (SetClipboardData(13 /* CF_UNICODETEXT */, h) == IntPtr.Zero) { GlobalFree(h); throw new Win32Exception(); }
        }
        finally { CloseClipboard(); }
    }

    // ---------- key names ----------

    private static readonly Dictionary<string, ushort> Names = BuildNames();

    private static Dictionary<string, ushort> BuildNames()
    {
        var d = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            ["ctrl"] = 0x11, ["control"] = 0x11, ["shift"] = 0x10, ["alt"] = 0x12, ["win"] = 0x5B, ["lwin"] = 0x5B,
            ["enter"] = 0x0D, ["return"] = 0x0D, ["esc"] = 0x1B, ["escape"] = 0x1B, ["tab"] = 0x09, ["space"] = 0x20,
            ["backspace"] = 0x08, ["delete"] = 0x2E, ["del"] = 0x2E, ["insert"] = 0x2D, ["ins"] = 0x2D,
            ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pgup"] = 0x21, ["pagedown"] = 0x22, ["pgdn"] = 0x22,
            ["up"] = 0x26, ["down"] = 0x28, ["left"] = 0x25, ["right"] = 0x27,
            ["printscreen"] = 0x2C, ["prtsc"] = 0x2C, ["pause"] = 0x13, ["capslock"] = 0x14, ["numlock"] = 0x90, ["scrolllock"] = 0x91,
            ["volumeup"] = 0xAF, ["volumedown"] = 0xAE, ["volumemute"] = 0xAD,
            ["playpause"] = 0xB3, ["nexttrack"] = 0xB0, ["prevtrack"] = 0xB1, ["stop"] = 0xB2, ["menu"] = 0x5D, ["apps"] = 0x5D,
            ["plus"] = 0xBB, ["minus"] = 0xBD, ["comma"] = 0xBC, ["period"] = 0xBE,
        };
        for (var c = 'a'; c <= 'z'; c++) d[c.ToString()] = (ushort)char.ToUpperInvariant(c);
        for (var c = '0'; c <= '9'; c++) { d[c.ToString()] = c; d["num" + c] = (ushort)(0x60 + (c - '0')); }
        for (var i = 1; i <= 24; i++) d["f" + i] = (ushort)(0x70 + i - 1);
        return d;
    }

    internal static List<ushort> ParseCombo(string combo)
    {
        var parts = combo.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts.Any(p => p.Length == 0)) throw new ActionException("params.invalid", $"'keys' \"{combo}\" is not a key combination");
        var keys = new List<ushort>();
        foreach (var p in parts)
        {
            if (!Names.TryGetValue(p, out var vk)) throw new ActionException("params.invalid", $"'keys': unknown key \"{p}\" in \"{combo}\"");
            keys.Add(vk);
        }
        return keys;
    }

    private static bool Extended(ushort vk) => vk is >= 0x21 and <= 0x2E or 0x5B or 0x5D or 0x90 or >= 0xAD and <= 0xB3;

    // ---------- SendInput ----------

    private static INPUT Key(ushort vk, bool up) => new()
    {
        type = 1,
        // The scan code too, like a real keyboard: games that read raw input see the right key. (Note: Fortnite still
        // switches full screen on any combination with F11, so shortcuts meant for other apps should avoid F11.)
        u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = (ushort)MapVirtualKey(vk, 0), dwFlags = (up ? 0x0002u : 0) | (Extended(vk) ? 0x0001u : 0) } },
    };

    private static INPUT Unicode(char ch, bool up) => new()
    {
        type = 1,
        u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = 0x0004u /* KEYEVENTF_UNICODE */ | (up ? 0x0002u : 0) } },
    };

    private static void Send(INPUT input)
    {
        if (SendInput(1, [input], Marshal.SizeOf<INPUT>()) != 1)
            throw new ActionException("internal", "Windows blocked the key press (is an admin window focused?)");
    }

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
    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr h);

    /// <summary>Used by the system service for screenshot shortcuts.</summary>
    internal static void Shortcut(params ushort[] keys)
    {
        foreach (var k in keys) Send(Key(k, false));
        for (var i = keys.Length - 1; i >= 0; i--) Send(Key(keys[i], true));
    }
}
