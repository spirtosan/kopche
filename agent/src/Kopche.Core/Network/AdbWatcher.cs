using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Network;

/// <summary>
/// USB support: whenever an Android device appears in adb, runs `adb reverse tcp:PORT tcp:PORT` so the deck
/// can reach the agent at 127.0.0.1 over the cable. Event-driven via `adb track-devices` (one long-lived
/// process, no polling). Disabled silently if adb is not installed.
/// Note: every adb device gets the reverse rule, not only paired ones (apps cannot learn their adb serial;
/// the rule is harmless and the deck still has to authenticate).
/// </summary>
public sealed class AdbWatcher : IDisposable
{
    private readonly string _adb;

    /// <summary>The adb this watcher runs.</summary>
    public string AdbPath => _adb;
    private readonly int _port;
    private readonly ILogger _log;
    private readonly CancellationTokenSource _cts = new();
    private readonly HashSet<string> _reversed = [];
    private Process? _track;

    public event Action<string>? Reversed;

    public IReadOnlyCollection<string> ReversedSerials { get { lock (_reversed) return _reversed.ToList(); } }

    private AdbWatcher(string adb, int port, ILogger log)
    {
        _adb = adb;
        _port = port;
        _log = log;
        _ = Task.Run(() => RunAsync(_cts.Token));
    }

    public static AdbWatcher? Start(string? configuredPath, int port, ILogger log, Func<string?, string?>? find = null)
    {
        var adb = (find ?? FindAdb)(configuredPath);
        if (adb == null)
        {
            log.LogInformation("adb not found: the USB cable needs the USB helper (PC editor → Settings → USB cable); Wi-Fi still works");
            return null;
        }
        log.LogInformation("adb found at {Adb}: USB decks are set up automatically", adb);
        return new AdbWatcher(adb, port, log);
    }

    public static string? FindAdb(string? configured)
    {
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured)) return configured;
        var exe = OperatingSystem.IsWindows() ? "adb.exe" : "adb";
        var candidates = new List<string>();
        foreach (var env in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
            if (Environment.GetEnvironmentVariable(env) is { Length: > 0 } sdk) candidates.Add(Path.Combine(sdk, "platform-tools", exe));
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", exe));
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            if (dir.Length > 0) candidates.Add(Path.Combine(dir, exe));
        // M22: Kopche's own copy of Google's adb, only when none is installed.
        return candidates.FirstOrDefault(File.Exists) ?? AdbSetup.Installed();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await TrackAsync(ct); }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { _log.LogWarning("adb track-devices ended: {Msg} (retrying in 10 s)", e.Message); }
            try { await Task.Delay(TimeSpan.FromSeconds(10), ct); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>adb track-devices prints 4 hex digits (length) followed by "serial\tstate\n" lines, on every change.</summary>
    private async Task TrackAsync(CancellationToken ct)
    {
        var psi = new ProcessStartInfo(_adb, "track-devices")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.ASCII,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("adb did not start");
        _track = p;
        using var reg = ct.Register(() => { try { p.Kill(); } catch { } });
        var reader = p.StandardOutput;
        var lenBuf = new char[4];
        while (!ct.IsCancellationRequested)
        {
            if (await ReadExactAsync(reader, lenBuf) < 4) break;
            var len = Convert.ToInt32(new string(lenBuf), 16);
            var body = new char[len];
            if (await ReadExactAsync(reader, body) < len) break;
            var devices = new string(body).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Split('\t'))
                .Where(parts => parts.Length >= 2 && parts[1] == "device")
                .Select(parts => parts[0])
                .ToHashSet();
            await ReconcileAsync(devices, ct);
        }
    }

    /// <summary>
    /// Reads exactly buf.Length characters, skipping CR: on Windows adb writes stdout in text mode, so LF
    /// arrives as CR LF while the length prefix counts only the LF.
    /// </summary>
    internal static async Task<int> ReadExactAsync(TextReader r, char[] buf)
    {
        var read = 0;
        var one = new char[1];
        while (read < buf.Length)
        {
            if (await r.ReadAsync(one.AsMemory()) == 0) break;
            if (one[0] == (char)13) continue; // CR
            buf[read++] = one[0];
        }
        return read;
    }

    private async Task ReconcileAsync(HashSet<string> online, CancellationToken ct)
    {
        string[] toAdd;
        lock (_reversed)
        {
            _reversed.IntersectWith(online);
            toAdd = online.Where(s => !_reversed.Contains(s)).ToArray();
        }
        foreach (var serial in toAdd)
        {
            var (code, output) = await RunAdbAsync(ct, "-s", serial, "reverse", $"tcp:{_port}", $"tcp:{_port}");
            if (code == 0)
            {
                lock (_reversed) _reversed.Add(serial);
                _log.LogInformation("USB: adb reverse tcp:{Port} set up for {Serial}", _port, serial);
                Reversed?.Invoke(serial);
            }
            else _log.LogWarning("USB: adb reverse failed for {Serial}: {Output}", serial, output.Trim());
        }
    }

    private async Task<(int code, string output)> RunAdbAsync(CancellationToken ct, params string[] args)
    {
        var psi = new ProcessStartInfo(_adb) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var output = await p.StandardOutput.ReadToEndAsync(ct) + await p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        return (p.ExitCode, output);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _track?.Kill(); } catch { }
    }
}
