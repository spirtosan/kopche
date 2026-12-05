using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;

namespace Kopche.Platform.Windows;

/// <summary>
/// Launch/close programs and answer "is X running". Only names that keys ask about are watched: exits are
/// event-driven (Process.Exited); starts outside Kopche are noticed by one cheap process-list read every 3 s,
/// and only while at least one name is watched.
/// </summary>
public sealed class ProcessService : IProcessService
{
    private readonly ILogger _log;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, bool> _watched = new(StringComparer.OrdinalIgnoreCase); // base name → running
    private readonly HashSet<int> _exitHooked = [];
    private readonly Timer _poll;

    public event Action? Changed;

    public ProcessService(ILogger<ProcessService> log)
    {
        _log = log;
        _poll = new Timer(_ => Poll(), null, Timeout.Infinite, Timeout.Infinite);
    }

    private static string BaseName(string app)
    {
        var n = Path.GetFileName(app.Trim());
        return n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n;
    }

    public bool IsRunning(string app)
    {
        var name = BaseName(app);
        lock (_gate)
            if (_watched.TryGetValue(name, out var running)) return running;
        var now = Check(name);
        lock (_gate)
        {
            _watched[name] = now;
            if (_watched.Count == 1) _poll.Change(3000, 3000);
        }
        return now;
    }

    /// <summary>Live check; hooks Exited on what it finds so closing is seen at once.</summary>
    private bool Check(string name)
    {
        var procs = Process.GetProcessesByName(name);
        foreach (var p in procs) HookExit(p);
        return procs.Length > 0;
    }

    private void HookExit(Process p)
    {
        try
        {
            lock (_gate) if (!_exitHooked.Add(p.Id)) { p.Dispose(); return; }
            p.EnableRaisingEvents = true;
            var id = p.Id;
            p.Exited += (_, _) => { lock (_gate) _exitHooked.Remove(id); p.Dispose(); Poll(); };
        }
        catch { p.Dispose(); /* no access to that process: the poll still sees it */ }
    }

    private void Poll()
    {
        string[] names;
        lock (_gate) names = [.. _watched.Keys];
        if (names.Length == 0) return;
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            if (names.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase)) { running.Add(p.ProcessName); HookExit(p); }
            else p.Dispose();
        }
        var changed = false;
        lock (_gate)
            foreach (var n in names)
            {
                var now = running.Contains(n);
                if (_watched[n] != now) { _watched[n] = now; changed = true; }
            }
        if (changed) Changed?.Invoke();
    }

    // ---------- launch ----------

    /// <summary>"{6D809377-…}\Notepad++\notepad++.exe" → "C:\Program Files\Notepad++\notepad++.exe"; null when not that form.</summary>
    internal static string? KnownFolderExe(string appId)
    {
        if (!appId.StartsWith('{') || !appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        var end = appId.IndexOf('}');
        if (end < 0 || !Guid.TryParse(appId[..(end + 1)], out var folder)) return null;
        if (SHGetKnownFolderPath(folder, 0, IntPtr.Zero, out var p) != 0) return null;
        try { return Marshal.PtrToStringUni(p) + appId[(end + 1)..]; }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    public Task<LaunchOutcome> LaunchAsync(LaunchRequest r, CancellationToken ct)
    {
        var path = Environment.ExpandEnvironmentVariables(r.Path.Trim().Trim('"'));
        var isExe = path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        if (Path.IsPathRooted(path) && !File.Exists(path) && !Directory.Exists(path))
            throw new ActionException("app.not-found", path);
        var toFront = !r.NoFocus && r.Window == WindowMode.Normal;
        // "All apps" entries (shell:AppsFolder\<id>): a Store app is found by its id; a normal program listed as
        // {known folder}\…\x.exe is checked by its exe name like any other .exe.
        var appId = path.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase) ? path[17..] : null;
        if (appId != null && r.IfNotRunning)
        {
            if (appId.Contains('!') && StoreApps.FindWindow(appId) is var hwnd && hwnd != IntPtr.Zero)
            {
                if (toFront) Foreground.Activate(hwnd);
                return Task.FromResult(LaunchOutcome.AlreadyRunning);
            }
            if (KnownFolderExe(appId) is { } exe && Check(BaseName(exe)))
            {
                if (toFront) Foreground.BringToFront(BaseName(exe));
                return Task.FromResult(LaunchOutcome.AlreadyRunning);
            }
        }
        if (r.IfNotRunning && isExe && Check(BaseName(path)))
        {
            // Already open, maybe behind other windows: the press should show it.
            if (toFront) Foreground.BringToFront(BaseName(path));
            return Task.FromResult(LaunchOutcome.AlreadyRunning);
        }
        if (toFront) Foreground.Grant(); // else Windows opens it behind the current window (foreground lock)

        // ShellExecuteEx: works for .exe, scripts with a file association (.ahk), and gives control over activation.
        var show = r.Window switch
        {
            WindowMode.Hidden => 0,                          // SW_HIDE
            WindowMode.Minimized => r.NoFocus ? 7 : 2,       // SW_SHOWMINNOACTIVE / SW_SHOWMINIMIZED
            _ => r.NoFocus ? 4 : 1,                          // SW_SHOWNOACTIVATE / SW_SHOWNORMAL
        };
        var info = new SHELLEXECUTEINFO
        {
            cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
            fMask = 0x00000040 | 0x00000400 | 0x00008000,    // NOCLOSEPROCESS | FLAG_NO_UI | NOASYNC
            lpVerb = "open",
            lpFile = path,
            lpParameters = r.Args == null ? null : Environment.ExpandEnvironmentVariables(r.Args),
            lpDirectory = r.WorkDir != null ? Environment.ExpandEnvironmentVariables(r.WorkDir) : Path.IsPathRooted(path) ? Path.GetDirectoryName(path) : null,
            nShow = show,
        };
        if (!ShellExecuteEx(ref info))
        {
            var err = Marshal.GetLastWin32Error();
            throw new ActionException(err is 2 or 3 ? "app.not-found" : "app.launch-failed", $"{path}: {new Win32Exception(err).Message}");
        }
        if (info.hProcess != IntPtr.Zero)
        {
            try
            {
                var p = Process.GetProcessById(GetProcessId(info.hProcess));
                lock (_gate) if (_watched.ContainsKey(p.ProcessName)) _watched[p.ProcessName] = true;
                HookExit(p);
            }
            catch { /* already exited (launcher stubs) */ }
            finally { CloseHandle(info.hProcess); }
        }
        _log.LogInformation("Launched {Path} ({Window}, noFocus {NoFocus})", path, r.Window, r.NoFocus);
        Task.Delay(500, CancellationToken.None).ContinueWith(_ => Poll(), TaskScheduler.Default); // launchers start the real exe a bit later
        Changed?.Invoke();
        return Task.FromResult(LaunchOutcome.Started);
    }

    // ---------- close ----------

    public async Task<int> CloseAsync(string app, bool kill, int timeoutMs, CancellationToken ct)
    {
        var procs = Process.GetProcessesByName(BaseName(app));
        if (procs.Length == 0) return 0;
        var pids = procs.Select(p => (uint)p.Id).ToHashSet();
        // WM_CLOSE to every top-level window of those processes, hidden ones too (an AutoHotkey script's main window is hidden).
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pids.Contains(pid)) PostMessage(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);

        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline && procs.Any(p => !HasExited(p))) await Task.Delay(100, ct);
        var left = procs.Where(p => !HasExited(p)).ToList();
        if (left.Count > 0 && kill)
        {
            foreach (var p in left) try { p.Kill(entireProcessTree: false); } catch { }
            await Task.Delay(200, ct);
            left = left.Where(p => !HasExited(p)).ToList();
        }
        foreach (var p in procs) p.Dispose();
        Poll();
        if (left.Count > 0) throw new ActionException("app.close-failed", kill ? $"{app} could not be stopped" : $"{app} is still running (set \"kill\": true to force)");
        _log.LogInformation("Closed {App} ({N} process(es))", app, pids.Count);
        return pids.Count;
    }

    private static bool HasExited(Process p) { try { return p.HasExited; } catch { return true; } }

    public void Dispose() => _poll.Dispose();

    // ---------- interop ----------

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHELLEXECUTEINFO
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public string? lpVerb;
        public string lpFile;
        public string? lpParameters;
        public string? lpDirectory;
        public int nShow;
        public IntPtr hInstApp;
        public IntPtr lpIDList;
        public string? lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIconOrMonitor;
        public IntPtr hProcess;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO info);

    [DllImport("kernel32.dll")]
    private static extern int GetProcessId(IntPtr process);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
}

/// <summary>Lock, open URL, open file.</summary>
public sealed class SystemService(ILogger<SystemService> log) : ISystemService
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool LockWorkStation();

    public void Lock()
    {
        if (!LockWorkStation()) throw new ActionException("internal", new Win32Exception(Marshal.GetLastWin32Error()).Message);
        log.LogInformation("PC locked");
    }

    public void OpenUrl(string url, string? browser)
    {
        if (browser != null) Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(browser), url) { UseShellExecute = true })?.Dispose();
        else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }

    public void OpenFile(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) throw new ActionException("file.not-found", path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    }

    public async Task<int?> RunAsync(string command, string shell, bool hidden, bool wait, CancellationToken ct)
    {
        var psi = shell switch
        {
            "cmd" => new ProcessStartInfo("cmd.exe", ["/c", command]),
            "powershell" => new ProcessStartInfo("powershell.exe", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", command]),
            _ => SplitProgram(command),
        };
        psi.UseShellExecute = false;
        psi.CreateNoWindow = hidden;
        if (hidden) psi.WindowStyle = ProcessWindowStyle.Hidden;
        Process? p;
        try { p = Process.Start(psi); }
        catch (Win32Exception e) when (e.NativeErrorCode == 2) { throw new ActionException("app.not-found", psi.FileName); }
        catch (Win32Exception e) { throw new ActionException("app.launch-failed", e.Message); }
        if (p == null) throw new ActionException("app.launch-failed", psi.FileName);
        using (p)
        {
            log.LogInformation("run ({Shell}): {Command}", shell, command);
            if (!wait) return null;
            await p.WaitForExitAsync(ct); // on timeout the program keeps running; the step reports step.timeout
            return p.ExitCode;
        }
    }

    /// <summary>shell "none": "C:\Path\app.exe" -x y → program + arguments (quotes around the program allowed).</summary>
    private static ProcessStartInfo SplitProgram(string command)
    {
        command = command.Trim();
        string exe, args;
        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            if (end < 0) throw new ActionException("params.invalid", "'command' has an unclosed quote");
            exe = command[1..end]; args = command[(end + 1)..].Trim();
        }
        else
        {
            var sp = command.IndexOf(' ');
            exe = sp < 0 ? command : command[..sp]; args = sp < 0 ? "" : command[(sp + 1)..].Trim();
        }
        return new ProcessStartInfo(Environment.ExpandEnvironmentVariables(exe), args);
    }

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    public void Power(string action)
    {
        log.LogWarning("Power action: {Action}", action);
        switch (action)
        {
            case "sleep":
                if (!SetSuspendState(false, false, false)) throw new ActionException("internal", new Win32Exception(Marshal.GetLastWin32Error()).Message);
                break;
            case "shutdown": Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false })?.Dispose(); break;
            case "restart": Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false })?.Dispose(); break;
            default: throw new ActionException("params.invalid", $"unknown power action '{action}'");
        }
    }

    /// <summary>Uses Windows' own shortcuts: Win+Shift+S (snip overlay), Win+PrintScreen (PNG in Pictures\Screenshots).</summary>
    public string? Screenshot(string mode, string? folder)
    {
        const ushort win = 0x5B, shift = 0x10, s = 0x53, prtsc = 0x2C;
        if (mode == "snip") { InputService.Shortcut(win, shift, s); return null; }
        InputService.Shortcut(win, prtsc);
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
    }
}
