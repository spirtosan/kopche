using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using LibreHardwareMonitor.Hardware;

namespace Kopche.Sensors;

/// <summary>
/// Kopche.Sensors.exe
///   --setup   (elevated, started by the agent with one UAC prompt) copy this folder to Program Files, install PawnIO if
///             missing (pinned official installer, checked by SHA-256), register the logon task, start it. Exit 0 = ok.
///   --run     (elevated, from the task) read the CPU temperature every 2 s and answer on the pipe "KopcheSensors".
///   --remove  (elevated) delete the task and the Program Files copy.
/// The pipe answers one JSON line and closes: {"v":1,"version":"0.1.0","cpuTemp":54.3} (cpuTemp null when unknown).
/// </summary>
public static class Program
{
    public const string PipeName = "KopcheSensors";
    public const string TaskName = @"Kopche\Sensors";
    private static readonly string InstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Kopche", "Sensors");
    private static readonly string Version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0";

    // PawnIO 2.2.0 official installer (github.com/namazso/PawnIO.Setup), signed by namazso; pinned by hash.
    private const string PawnIoUrl = "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe";
    private const string PawnIoSha256 = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            return args.FirstOrDefault() switch
            {
                "--setup" => Setup(),
                "--run" => Run(),
                "--remove" => Remove(),
                _ => 2,
            };
        }
        catch (Exception e)
        {
            Log($"{args.FirstOrDefault()} failed: {e}");
            return 1;
        }
    }

    // ---------- setup ----------

    private static int Setup()
    {
        if (!IsAdmin()) return 3;
        Log($"setup {Version} from {AppContext.BaseDirectory}");
        Kill(); // an older running copy holds its files
        CopyFolder(AppContext.BaseDirectory, InstallDir);
        if (!LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled) InstallPawnIo();
        RegisterTask();
        Schtasks($"/Run /TN \"{TaskName}\"");
        Log("setup done");
        return 0;
    }

    private static void InstallPawnIo()
    {
        // Downloaded into the admin-only Program Files folder (not %TEMP%) so nothing can swap it before it runs.
        var file = Path.Combine(InstallDir, "PawnIO_setup.exe");
        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) })
            File.WriteAllBytes(file, http.GetByteArrayAsync(PawnIoUrl).GetAwaiter().GetResult());
        try
        {
            var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
            if (hash != PawnIoSha256) throw new InvalidOperationException($"PawnIO installer hash mismatch: {hash}");
            using var p = Process.Start(new ProcessStartInfo(file, "-install -silent") { UseShellExecute = false })!;
            p.WaitForExit();
            Log($"PawnIO installer exit {p.ExitCode}");
            if (p.ExitCode != 0) throw new InvalidOperationException($"PawnIO installer failed ({p.ExitCode})");
        }
        finally { File.Delete(file); }
    }

    private static void RegisterTask()
    {
        var user = WindowsIdentity.GetCurrent().Name;
        var exe = Path.Combine(InstallDir, "Kopche.Sensors.exe");
        // XML instead of plain schtasks switches: no 3-day time limit, runs on battery too (laptops).
        var xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Kopche: shares the CPU temperature with the Kopche tray app.</Description></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{Esc(user)}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{Esc(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author"><Exec><Command>{Esc(exe)}</Command><Arguments>--run</Arguments></Exec></Actions>
            </Task>
            """;
        var xmlFile = Path.Combine(InstallDir, "task.xml");
        File.WriteAllText(xmlFile, xml, Encoding.Unicode);
        try { Schtasks($"/Create /TN \"{TaskName}\" /XML \"{xmlFile}\" /F"); }
        finally { File.Delete(xmlFile); }
    }

    private static string Esc(string s) => System.Security.SecurityElement.Escape(s);

    private static int Remove()
    {
        if (!IsAdmin()) return 3;
        Schtasks($"/Delete /TN \"{TaskName}\" /F", check: false);
        Kill();
        if (Directory.Exists(InstallDir) && !AppContext.BaseDirectory.StartsWith(InstallDir, StringComparison.OrdinalIgnoreCase))
            Directory.Delete(InstallDir, recursive: true);
        return 0;
    }

    private static void Schtasks(string args, bool check = true)
    {
        using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (check && p.ExitCode != 0) throw new InvalidOperationException($"schtasks {args.Split(' ')[0]} failed: {err.Trim()}");
    }

    private static void Kill()
    {
        foreach (var p in Process.GetProcessesByName("Kopche.Sensors"))
            if (p.Id != Environment.ProcessId) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
    }

    private static void CopyFolder(string from, string to)
    {
        if (Path.GetFullPath(from).TrimEnd('\\').Equals(Path.GetFullPath(to).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
        if (Directory.Exists(to)) Directory.Delete(to, recursive: true);
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest, overwrite: true);
        }
    }

    private static bool IsAdmin() => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    // ---------- run ----------

    private static volatile string _answer = "{}";

    private static int Run()
    {
        using var single = new Mutex(true, @"Global\KopcheSensors", out var first);
        if (!first) return 0;
        Log($"run {Version}, PawnIO {(LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled ? LibreHardwareMonitor.PawnIo.PawnIo.Version : "missing")}");
        var computer = new Computer { IsCpuEnabled = true };
        computer.Open();
        var reader = new Thread(() =>
        {
            while (true)
            {
                double? t = null;
                try { t = CpuTemp(computer); } catch (Exception e) { Log($"read failed: {e.Message}"); }
                _answer = JsonSerializer.Serialize(new { v = 1, version = Version, cpuTemp = t is { } d ? Math.Round(d, 1) : (double?)null });
                Thread.Sleep(2000);
            }
        }) { IsBackground = true };
        reader.Start();
        Serve();
        return 0;
    }

    /// <summary>The CPU's own overall reading: AMD "Core (Tctl/Tdie)", Intel "CPU Package"; else the hottest core.</summary>
    internal static double? CpuTemp(Computer computer)
    {
        var temps = new List<ISensor>();
        foreach (var hw in computer.Hardware.Where(h => h.HardwareType == HardwareType.Cpu))
        {
            hw.Update();
            temps.AddRange(hw.Sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value is > 0 and < 150));
        }
        var best = temps.FirstOrDefault(s => s.Name.Contains("Tctl/Tdie")) ?? temps.FirstOrDefault(s => s.Name.Contains("Package"))
            ?? temps.FirstOrDefault(s => s.Name.StartsWith("Core (Tctl"));
        return best?.Value ?? temps.Select(s => (double?)s.Value).Max();
    }

    private static void Serve()
    {
        // Only the signed-in user may read it (read-only); the answer is just a temperature.
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), PipeAccessRights.Read, AccessControlType.Allow));
        while (true)
        {
            try
            {
                using var pipe = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.Out, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.None, 0, 0, security);
                pipe.WaitForConnection();
                var bytes = Encoding.UTF8.GetBytes(_answer + "\n");
                pipe.Write(bytes);
                pipe.Flush();
                pipe.WaitForPipeDrain();
            }
            catch (Exception e) { Log($"pipe: {e.Message}"); Thread.Sleep(500); }
        }
    }

    // ---------- log ----------

    private static void Log(string line)
    {
        try
        {
            // Next to the installed exe (admin-only folder): an elevated process must not write where users can plant links.
            if (!Directory.Exists(InstallDir)) return;
            var dir = InstallDir;
            var file = Path.Combine(dir, "sensors.log");
            if (File.Exists(file) && new FileInfo(file).Length > 256 * 1024) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}\n");
        }
        catch { }
    }
}
