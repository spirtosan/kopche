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
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\Kopche.Agent", out var first);
        var opts = ParseArgs(args);
        if (!first && !opts.noTray)
        {
            // A second copy quits quietly (e.g. an old Startup-folder shortcut next to the Run key). Started by hand,
            // it asks the running copy to show where it is (a tray balloon, not a window).
            if (!opts.autostart && EventWaitHandle.TryOpenExisting(TrayApp.ShowEventName, out var show)) { show.Set(); show.Dispose(); }
            return 1;
        }

        var options = new AgentOptions { ConfigDir = opts.configDir ?? AgentOptions.DefaultConfigDir };
        options.AgentId = Kopche.Core.Network.AgentIdentity.LoadOrCreate(options.ConfigDir);
        options.SeedDefaults(Path.Combine(AppContext.BaseDirectory, "defaults"));
        options.LoadSettingsFile();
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

        // Start with Windows (tray copies only; demo, headless and e2e runs never touch the Run key).
        StartAtLogin? autoStart = null;
        if (!opts.noTray && !opts.demo && !opts.noAutostart && Environment.ProcessPath is { } exe)
        {
            var customConfig = opts.configDir != null && !SamePath(opts.configDir, AgentOptions.DefaultConfigDir) ? Path.GetFullPath(opts.configDir) : null;
            autoStart = new StartAtLogin(options.ConfigDir, new RunKeyStartupEntry(), StartAtLogin.CommandFor(exe, customConfig));
            try { Log.Information("Start with Windows: {On}", autoStart.Apply() ? "on" : "off"); }
            catch (Exception e) { Log.Warning(e, "Start with Windows: could not update the Run key"); }
        }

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

        if (opts.noTray)
        {
            // Headless (tests/automation): run until the process is killed or stdin closes.
            using var quit = new ManualResetEventSlim();
            AppDomain.CurrentDomain.ProcessExit += (_, _) => quit.Set();
            host.QuitRequested += () => quit.Set();
            quit.Wait();
        }
        else
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new TrayApp(host, opts.pair, quiet: opts.autostart));
        }

        host.StopAsync().GetAwaiter().GetResult();
        host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Log.CloseAndFlush();
        return 0;
    }

    private static (string? configDir, int? port, bool test, bool dryRun, bool noTray, bool noAdb, bool pair, bool demo, bool autostart, bool noAutostart, bool demoObs) ParseArgs(string[] args)
    {
        string? config = null; int? port = null; bool test = false, dry = false, noTray = false, noAdb = false, pair = false, demo = false, autostart = false, noAutostart = false, demoObs = false;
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
            }
        }
        return (config, port, test, dry, noTray, noAdb, pair, demo, autostart, noAutostart, demoObs);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
