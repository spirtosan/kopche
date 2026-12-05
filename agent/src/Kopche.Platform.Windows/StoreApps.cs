using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Kopche.Platform.Windows;

/// <summary>
/// Finds the open window of a Store app (an "All apps" id like <c>Microsoft.WindowsCalculator_8wekyb3d8bbwe!App</c>),
/// so "Open a program" can show it instead of opening a second one. Store app windows are a frame
/// (ApplicationFrameWindow, owned by ApplicationFrameHost) around the app's own window; when the app is minimized,
/// its own window leaves the frame and the frame is found by the same title.
/// </summary>
internal static class StoreApps
{
    /// <summary>The app's frame window, or zero when the app has no open window.</summary>
    public static IntPtr FindWindow(string appId)
    {
        var pids = new HashSet<uint>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
                if (string.Equals(AppIdOf((uint)p.Id), appId, StringComparison.OrdinalIgnoreCase)) pids.Add((uint)p.Id);
        }
        if (pids.Count == 0) return IntPtr.Zero;

        IntPtr found = IntPtr.Zero;
        var titles = new HashSet<string>();
        var frames = new List<(IntPtr Hwnd, string Title)>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            var cls = Text(h, GetClassName);
            if (cls == "ApplicationFrameWindow")
            {
                frames.Add((h, Text(h, GetWindowText)));
                EnumChildWindows(h, (c, _) =>
                {
                    GetWindowThreadProcessId(c, out var cp);
                    if (pids.Contains(cp)) { found = h; return false; }
                    return true;
                }, IntPtr.Zero);
                return found == IntPtr.Zero;
            }
            GetWindowThreadProcessId(h, out var pid);
            if (pids.Contains(pid) && Text(h, GetWindowText) is { Length: > 0 } t) titles.Add(t);
            return true;
        }, IntPtr.Zero);
        if (found != IntPtr.Zero) return found;
        // Minimized: the app's own window is on its own; its frame has the same title.
        return frames.FirstOrDefault(f => titles.Contains(f.Title)).Hwnd;
    }

    private static string? AppIdOf(uint pid)
    {
        var h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return null;
        try
        {
            uint len = 512;
            var sb = new StringBuilder((int)len);
            return GetApplicationUserModelId(h, ref len, sb) == 0 ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    private delegate int TextFn(IntPtr h, StringBuilder s, int n);
    private static string Text(IntPtr h, TextFn fn) { var sb = new StringBuilder(256); fn(h, sb, 256); return sb.ToString(); }

    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetApplicationUserModelId(IntPtr process, ref uint length, StringBuilder id);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
}
