using Kopche.Core.Config;
using Kopche.Core.Hosting;
using Kopche.Platform.Windows;
using Kopche.Plugins.Builtin;
using Kopche.Plugins.Obs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Kopche.Agent;

internal static class Program
{
    /// <summary>
    /// Kopche agent (tray app).
    /// Args: --config &lt;dir&gt;  --port &lt;n&gt;  --test (enable 127.0.0.1 test endpoint)  --demo (guide screenshots: fake media, no OBS, dry run)  --demo-obs (the same with OBS and real key runs)  --dry-run  --no-tray (console-less headless run)  --no-adb (no automatic adb reverse)  --pair (open the pairing QR window at start)
    ///   --autostart (started by Windows at sign-in: quiet, no balloon)  --no-autostart (tests: leave the Run key alone)
    ///   --restarted-from &lt;pid&gt; (tray "Restart Kopche": wait for the old copy to quit instead of quitting quietly)
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\Kopche.Agent", out var first);
        var opts = ParseArgs(args);
        // "Restart Kopche": the old copy is still quitting; wait for its lock instead of quitting quietly.
        if (!first && opts.restartedFrom != null) first = Restart.WaitForTurn(mutex, Restart.WaitForOld);
        var handover = Restart.TakeHandover(); // read and cleared at once: programs Kopche starts never inherit it
        if (!first && !opts.noTray)
        {
            // A second copy quits quietly (e.g. an old Startup-folder shortcut next to the Run key). Started by hand,
            // it asks the running copy to show where it is (a tray balloon, not a window).
            if (!opts.autostart && EventWaitHandle.TryOpenExisting(TrayApp.ShowEventName, out var show)) { show.Set(); show.Dispose(); }
            return 1;
        }

        var options = new AgentOptions { ConfigDir = opts.configDir ?? AgentOptions.DefaultConfigDir };
        if (handover is { } h) { options.PreferredEditorPort = h.Port; options.EditorSecret = h.Secret; }
        options.AgentId = Kopche.Core.Network.AgentIdentity.LoadOrCreate(options.ConfigDir);
        var defaultsDir = Path.Combine(AppContext.BaseDirectory, "defaults");
        options.SeedDefaults(defaultsDir);
        // M18: a broken settings.json, layout or recipe file never stops Kopche: moved aside, last good copy used.
        if (ConfigRescue.RescueSettings(options.ConfigDir, defaultsDir, f => new AgentOptions { ConfigDir = options.ConfigDir }.LoadSettingsFile(f), DateTime.Now) is { } rs)
            options.StartupRescues.Add(rs);
        options.LoadSettingsFile();
        options.StartupRescues.AddRange(ConfigRescue.RescueLayout(options.ConfigDir, defaultsDir,
            () => Kopche.Core.Layout.LayoutConfig.Load(options.ConfigDir), DateTime.Now));
        if (options.Language != "auto")
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(options.Language);
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
            System.Globalization.CultureInfo.CurrentUICulture = culture;
        }
        if (opts.port is { } p) options.Port = p;
        if (opts.test) options.TestEndpoint = true;
        if (opts.dryRun) options.DryRun = true;
        if (opts.noAdb) options.AutoAdbReverse = false;
        if (opts.demo)
        {
            // Guide screenshots (tools/guide-shots.ps1): nothing personal on screen and nothing really runs.
            options.AgentName = "My PC";
            Kopche.Plugins.Obs.ObsAppAudio.DemoRunning =
            [
                new("Discord.exe", "Discord", "headset_mic"), new("FortniteClient-Win64-Shipping.exe", "Fortnite", "sports_esports"),
                new("chrome.exe", "Google Chrome", "public"),
            ];
            Kopche.Core.Editor.RunningPrograms.Demo =
            [
                new("Discord.exe", "Discord"), new("FortniteClient-Win64-Shipping.exe", "Fortnite"),
                new("chrome.exe", "Google Chrome"), new("obs64.exe", "OBS Studio"),
            ];
            if (!opts.demoObs)
            {
                options.DryRun = true;
                options.ObsPort = 1; // no OBS: scene keys show as "OBS is closed"
            }
            // --demo-obs: the guide's "Keep things off stream" pictures. OBS on its test scene collection
            // (tools/obs-test.mjs) and keys really run; the pictures only press the private keys.
        }

        Directory.CreateDirectory(options.LogsDir);
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
            .WriteTo.File(Path.Combine(options.LogsDir, "agent-.log"),
                rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7, fileSizeLimitBytes: 10_000_000,
                rollOnFileSizeLimit: true, shared: true,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
        foreach (var r in options.StartupRescues)
            Log.Warning("Start-up: {File} could not be used (line {Line}: {Detail}); moved to {MovedTo}, started with {From}", r.File, r.Line, r.Detail, r.MovedTo, r.From);

        // Start with Windows (tray copies only; demo, headless and e2e runs never touch the Run key).
        StartAtLogin? autoStart = null;
        if (!opts.noTray && !opts.demo && !opts.noAutostart && Environment.ProcessPath is { } exe)
        {
            var customConfig = opts.configDir != null && !SamePath(opts.configDir, AgentOptions.DefaultConfigDir) ? Path.GetFullPath(opts.configDir) : null;
            autoStart = new StartAtLogin(options.ConfigDir, new RunKeyStartupEntry(), StartAtLogin.CommandFor(exe, customConfig));
            try { Log.Information("Start with Windows: {On}", autoStart.Apply() ? "on" : "off"); }
            catch (Exception e) { Log.Warning(e, "Start with Windows: could not update the Run key"); }
        }
        // Guide pictures: the demo's "Start with Windows" switch works, but only in memory (Windows is never touched).
        else if (opts.demo) { autoStart = new StartAtLogin(options.ConfigDir, new DemoStartupEntry(), "demo"); autoStart.Apply(); }

        AgentHost host;
        try
        {
            // Built on a thread-pool (MTA) thread: Core Audio and the state providers must not live on the tray's STA thread.
            host = Task.Run(async () =>
            {
                var h = AgentHost.Create(options, l => l.AddSerilog(dispose: false).SetMinimumLevel(LogLevel.Information),
                    s =>
                    {
                        s.AddWindowsPlatform().AddBuiltinPlugins().AddObsPlugins();
                        if (opts.demo) s.AddSingleton<Kopche.Core.Platform.IMediaService, DemoMedia>(); // last one wins
                        // Game push-to-talk in the guide pictures: "Fortnite" is in front for it, and no key is really sent.
                        if (opts.demo) s.AddSingleton(sp => new Kopche.Plugins.Builtin.GamePushToTalk(new DemoHeldKeys(), new DemoFront(),
                            sp.GetRequiredService<Kopche.Core.Platform.IAudioGroups>(), sp.GetRequiredService<ILogger<Kopche.Plugins.Builtin.GamePushToTalk>>()));
                        if (autoStart != null) s.AddSingleton(autoStart);
                    });
                await h.StartAsync();
                return h;
            }).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            Log.Fatal(e, "Agent failed to start");
            Log.CloseAndFlush();
            if (!opts.noTray) MessageBox.Show(Strings.Get("StartFailed", e.Message), "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }

        var restart = false;
        host.RestartRequested += () => restart = true;
        if (opts.noTray)
        {
            // Headless (tests/automation): run until the process is killed or stdin closes.
            using var quit = new ManualResetEventSlim();
            AppDomain.CurrentDomain.ProcessExit += (_, _) => quit.Set();
            host.QuitRequested += () => quit.Set();
            host.RestartRequested += () => quit.Set();
            quit.Wait();
        }
        else
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new TrayApp(host, opts.pair, quiet: opts.autostart, restarted: opts.restartedFrom != null));
        }

        var editorPort = host.EditorPort;
        var editorSecret = host.EditorSecret;
        host.StopAsync().GetAwaiter().GetResult();
        host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        if (restart)
        {
            // Ports are closed now; let go of the lock, then start the new copy (it waits for the lock anyway).
            if (first) { try { mutex.ReleaseMutex(); } catch (ApplicationException) { } }
            StartNewCopy(args, editorPort, editorSecret);
        }
        Log.CloseAndFlush();
        return 0;
    }

    /// <summary>Tray → Restart Kopche: the same .exe with the same start options.</summary>
    private static void StartNewCopy(string[] args, int editorPort, string editorSecret)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, WorkingDirectory = Environment.CurrentDirectory };
            foreach (var a in Restart.ArgsFor(args, Environment.ProcessId)) psi.ArgumentList.Add(a);
            if (editorPort != 0) psi.Environment[Restart.HandoverVariable] = Restart.Handover(editorPort, editorSecret);
            System.Diagnostics.Process.Start(psi)?.Dispose();
            Log.Information("Restart: new copy started ({Args})", string.Join(" ", psi.ArgumentList));
        }
        catch (Exception e)
        {
            Log.Error(e, "Restart: could not start the new copy");
            MessageBox.Show(Strings.Get("StartFailed", e.Message), "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static (string? configDir, int? port, bool test, bool dryRun, bool noTray, bool noAdb, bool pair, bool demo, bool autostart, bool noAutostart, bool demoObs, int? restartedFrom) ParseArgs(string[] args)
    {
        string? config = null; int? port = null, restartedFrom = null; bool test = false, dry = false, noTray = false, noAdb = false, pair = false, demo = false, autostart = false, noAutostart = false, demoObs = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--config" when i + 1 < args.Length: config = args[++i]; break;
                case "--port" when i + 1 < args.Length: port = int.Parse(args[++i]); break;
                case "--test": test = true; break;
                case "--dry-run": dry = true; break;
                case "--no-tray": noTray = true; break;
                case "--no-adb": noAdb = true; break;
                case "--pair": pair = true; break;
                case "--demo": demo = true; break;
                case "--demo-obs": demo = true; demoObs = true; break;
                case StartAtLogin.Flag: autostart = true; break;
                case "--no-autostart": noAutostart = true; break;
                case Restart.Flag when i + 1 < args.Length: restartedFrom = int.TryParse(args[++i], out var pid) ? pid : 0; break;
            }
        }
        return (config, port, test, dry, noTray, noAdb, pair, demo, autostart, noAutostart, demoObs, restartedFrom);
    }

    /// <summary>--demo: a startup entry that lives only in memory.</summary>
    private sealed class DemoStartupEntry : IStartupEntry
    {
        private string? _command;
        public string? Read() => _command;
        public void Write(string command) => _command = command;
        public void Delete() => _command = null;
        public bool DisabledByWindows => false;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
