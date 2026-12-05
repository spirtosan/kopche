using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json.Nodes;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;

namespace Kopche.Platform.Windows;

/// <summary>
/// CPU temperature from the elevated Kopche.Sensors helper (pipe "KopcheSensors", one JSON line per connect).
/// The helper ships in sensors\ next to the agent; <see cref="Offer"/> runs its one-time setup with a UAC prompt
/// (it copies itself to Program Files, installs PawnIO if needed and adds a logon task). A "no" is remembered in
/// sensors-declined (config dir) so the prompt does not come back on every start; the tray item asks again.
/// </summary>
public sealed class CpuSensor(Kopche.Core.Config.AgentOptions options, ILogger<CpuSensor> log) : ISensorSetup
{
    private static readonly string Bundled = Path.Combine(AppContext.BaseDirectory, "sensors", "Kopche.Sensors.exe");
    private readonly string _declined = Path.Combine(options.ConfigDir, "sensors-declined");
    private int _offered; // 0 = not yet this run
    private string? _helperVersion;

    /// <summary>°C, or null when the helper is not running / can't tell.</summary>
    public double? Read()
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", "KopcheSensors", PipeDirection.In);
            pipe.Connect(300);
            using var reader = new StreamReader(pipe);
            var json = JsonNode.Parse(reader.ReadLine() ?? "{}");
            _helperVersion = json?["version"]?.GetValue<string>();
            return json?["cpuTemp"]?.GetValue<double?>();
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            _helperVersion = null;
            return null;
        }
    }

    /// <summary>True when the running helper is older/newer than the one shipped with this agent (setup again to update).</summary>
    private bool Outdated => _helperVersion != null && File.Exists(Bundled) && FileVersionInfo.GetVersionInfo(Bundled).ProductVersion is { } v
        && !v.StartsWith(_helperVersion, StringComparison.Ordinal);

    public void Offer(bool askAgain)
    {
        if (!File.Exists(Bundled)) return;
        if (!askAgain && (File.Exists(_declined) || Interlocked.Exchange(ref _offered, 1) == 1)) return;
        if (!askAgain && Read() != null && !Outdated) return;
        _ = Task.Run(Setup);
    }

    private void Setup()
    {
        log.LogInformation("CPU temperature: asking to set up the sensor helper");
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Bundled, "--setup") { UseShellExecute = true, Verb = "runas" })!;
            p.WaitForExit();
            if (p.ExitCode == 0) { File.Delete(_declined); log.LogInformation("CPU temperature: helper set up"); }
            else log.LogWarning("CPU temperature: helper setup failed (exit {Code}); see Program Files/Kopche/Sensors/sensors.log", p.ExitCode);
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) // the user said no at the UAC prompt
        {
            log.LogInformation("CPU temperature: the user declined; not asking again (tray menu asks again)");
            try { File.WriteAllText(_declined, DateTime.Now.ToString("O")); } catch (IOException) { }
        }
        catch (Exception e) { log.LogWarning("CPU temperature: could not start the helper setup: {Msg}", e.Message); }
    }
}
