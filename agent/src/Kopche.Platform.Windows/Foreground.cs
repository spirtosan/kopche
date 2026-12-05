using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Kopche.Platform.Windows;

/// <summary>
/// Bringing a window to the front from the agent. Windows only lets the program that got the last keyboard/mouse
/// input do that ("foreground lock"); the agent reacts to a phone, not to input, so a program it starts would open
/// behind the current window. Fix: send one unassigned key (VK 0x88, no program reacts to it), which makes the agent
/// the last-input program, then pass that right on to any process (AllowSetForegroundWindow(ASFW_ANY)) so the program
/// being started may take the front itself.
/// </summary>
internal static class Foreground
{
    private const ushort UnassignedKey = 0x88; // 0x88–0x8F are unassigned virtual keys
    private const uint KeyUp = 0x0002;

    public static void Grant()
    {
        INPUT[] inputs =
        [
            new() { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = UnassignedKey } } },
            new() { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = UnassignedKey, dwFlags = KeyUp } } },
        ];
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        AllowSetForegroundWindow(-1);
    }

    /// <summary>Restores (if minimized) and brings to the front the first window of a running program. False = none found.</summary>
    public static bool BringToFront(string processName)
    {
        foreach (var p in Process.GetProcessesByName(processName))
        {
            using (p)
            {
                var hwnd = p.MainWindowHandle;
                if (hwnd == IntPtr.Zero) continue;
                Activate(hwnd);
                return true;
            }
        }
        return false;
    }

    /// <summary>Restores the window if minimized and puts it in front.</summary>
    public static void Activate(IntPtr hwnd)
    {
        Grant();
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9); // SW_RESTORE
        SetForegroundWindow(hwnd);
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
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
}
