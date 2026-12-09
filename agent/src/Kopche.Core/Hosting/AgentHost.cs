using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Config;
using Kopche.Core.Devices;
using Kopche.Core.Network;
using Kopche.Core.Layout;
using Kopche.Core.Protocol;
using Kopche.Core.Platform;
using Kopche.Core.Server;
using Kopche.Core.State;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Net;

namespace Kopche.Core.Hosting;

/// <summary>
/// Builds and runs the agent's network side: the deck WebSocket server and (optionally) the
/// localhost-only test endpoint. Used by the tray app and by integration tests.
/// </summary>
public sealed class AgentHost : IAsyncDisposable
{
    private readonly WebApplication _app;
    private ConfigWatcher? _watcher;
    private MdnsAdvertiser? _mdns;
    private Timer? _safetyNet;

    public DeckServer Server { get; }
    public AgentOptions Options { get; }
    public StateHub Hub => _app.Services.GetRequiredService<StateHub>();
    public KeyLooks Looks => Server.Looks;
    public IServiceProvider Services => _app.Services;

    /// <summary>Actual deck port (useful when the options asked for port 0).</summary>
    public int Port { get; private set; }
    public int TestPort { get; private set; }

    /// <summary>PC editor (M8): loopback port, 0 when off. Open <see cref="EditorUrl"/> in a browser.</summary>
    public int EditorPort { get; private set; }
    private readonly string _editorSecret;
    /// <summary>The PC editor secret (handed to the next copy on "Restart Kopche").</summary>
    public string EditorSecret => _editorSecret;
    public string? EditorUrl => EditorPort != 0 ? $"http://127.0.0.1:{EditorPort}/edit{(Options.Language == "auto" ? "" : "?lang=" + Options.Language)}#{_editorSecret}" : null;

    /// <summary>The user guide in the PC's language (M14); null when the editor port is off.</summary>
    public string? GuideUrl => EditorPort != 0
        ? $"http://127.0.0.1:{EditorPort}/guide/{Editor.GuideWeb.LanguageFor(Options.Language == "auto" ? System.Globalization.CultureInfo.CurrentUICulture.Name : Options.Language)}/"
        : null;

    /// <summary>Raised by POST /test/quit; the app should run its normal Quit path.</summary>
    public event Action? QuitRequested;

    /// <summary>"Restart Kopche" was asked for (tray, PC editor, /test/restart) and settings.json is readable: the app
    /// starts a new copy and quits (see <see cref="Config.Restart"/>).</summary>
    public event Action? RestartRequested;

    /// <summary>Guide pictures (test endpoint only): the tray app draws its menu into a PNG at the given path.</summary>
    public Func<string, bool>? TrayPicture { get; set; }

    /// <summary>Tests and guide pictures (test endpoint only): the tray app opens one of its dialogs ("putback-obs"), as a
    /// click on its menu item would. False = no such item.</summary>
    public Func<string, bool>? TrayOpen { get; set; }

    /// <summary>
    /// Restart, unless settings.json has a mistake: then nothing happens and the answer says which line is wrong (in
    /// <paramref name="locale"/>). null = the restart is on its way.
    /// </summary>
    public string? RequestRestart(string? locale, TimeSpan delay = default)
    {
        if (Config.SettingsFile.Check(Options.ConfigDir) is { } problem)
        {
            _app.Services.GetRequiredService<ILogger<AgentHost>>().LogWarning("Restart refused: settings.json line {Line}: {Detail}", problem.Line, problem.Detail);
            return Config.SettingsFile.ProblemText(problem, locale);
        }
        _app.Services.GetRequiredService<ILogger<AgentHost>>().LogInformation("Restart requested");
        // From a web page: a moment for the answer to go out before the app starts quitting.
        if (delay > TimeSpan.Zero) _ = Task.Run(async () => { await Task.Delay(delay); RestartRequested?.Invoke(); });
        else RestartRequested?.Invoke();
        return null;
    }

    private AgentHost(WebApplication app, DeckServer server, AgentOptions options)
    {
        _app = app;
        Server = server;
        Options = options;
        _editorSecret = Editor.EditorWeb.ValidSecret(options.EditorSecret) ?? Editor.EditorWeb.NewSecret();
    }

    /// <param name="services">Composition hook: platform services (IAudioService…), state providers and action
    /// plugins. Anything not registered falls back to <see cref="NullPlatform"/> (state "unavailable").</param>
    public static AgentHost Create(AgentOptions options, Action<ILoggingBuilder>? logging = null, Action<IServiceCollection>? services = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        // The editor port is chosen now (not by Kestrel) so it is known before start; loopback only.
        var editorPort = options.EditorWeb ? (options.EditorPort != 0 ? options.EditorPort
            : options.PreferredEditorPort is { } before && LoopbackPortFree(before) ? before : FreeLoopbackPort()) : 0;
        builder.Logging.ClearProviders();
        logging?.Invoke(builder.Logging);
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Parse(options.BindAddress), options.Port);
            if (options.TestEndpoint) k.Listen(IPAddress.Loopback, options.TestPort);
            if (editorPort != 0) k.Listen(IPAddress.Loopback, editorPort);
            k.AddServerHeader = false;
        });

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(sp => LayoutConfig.Load(options.ConfigDir, generators: sp.GetServices<IKeyGenerator>()));
        builder.Services.AddSingleton(new DeviceRegistry(options.ConfigDir));
        builder.Services.AddSingleton(new PairingService());
        builder.Services.AddSingleton<DeckBatteries>();
        builder.Services.AddSingleton<IStateProvider, PhoneStateProvider>();
        builder.Services.AddSingleton<Actions.IOptionsSource, DecksOptions>();
        services?.Invoke(builder.Services);
        builder.Services.TryAddSingleton<IAudioService, NullPlatform.Audio>();
        builder.Services.TryAddSingleton<IMediaService, NullPlatform.Media>();
        builder.Services.TryAddSingleton<IProcessService, NullPlatform.Processes>();
        builder.Services.TryAddSingleton<ISystemService, NullPlatform.SystemActions>();
        builder.Services.TryAddSingleton<IInputService, NullPlatform.Input>();
        builder.Services.TryAddSingleton<IForegroundWatcher, NullPlatform.NoForeground>();
        builder.Services.TryAddSingleton<IHeldKeys, NullPlatform.NoHeldKeys>();
        builder.Services.AddSingleton<StateStore>();
        builder.Services.AddSingleton<EventLog>();
        builder.Services.AddSingleton<StateHub>();
        builder.Services.AddSingleton<VarStore>();
        builder.Services.AddSingleton<KeyLooks>();
        builder.Services.AddSingleton<PluginRegistry>();
        builder.Services.AddSingleton<RecipeRunner>();
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<Backup.ObsBackup>(sp => new Backup.ObsBackup(sp.GetRequiredService<AgentOptions>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<Backup.ObsBackup>>(),
            Environment.GetEnvironmentVariable("KOPCHE_OBS_DIR"))); // tests point it at a copy
        builder.Services.AddSingleton<Backup.BackupService>();
        builder.Services.AddSingleton<Backup.AutoCopy>();
        builder.Services.AddSingleton<Editor.EditorService>();
        builder.Services.AddSingleton<UsbHelper>();
        builder.Services.AddSingleton<Editor.SettingsPage>();
        builder.Services.TryAddSingleton<Chat.IChatConnection, Chat.TwitchConnection>();
        builder.Services.AddSingleton<Chat.ChatHub>();
        builder.Services.AddSingleton(new Chat.EmoteCache(Path.Combine(options.ConfigDir, "cache", "emotes")));
        builder.Services.AddSingleton<Editor.ILayoutStore>(sp => sp.GetRequiredService<Editor.EditorService>());
        builder.Services.AddSingleton<DeckServer>();
        // Quit must be quick: decks are told immediately (CloseAll), nothing should hold the process for 30 s.
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));

        var app = builder.Build();
        app.Services.GetRequiredService<KeyLooks>().UseVars(app.Services.GetRequiredService<VarStore>());
        var registry = app.Services.GetRequiredService<PluginRegistry>();
        app.Services.GetRequiredService<KeyLooks>().UseTurnedOff(registry.IsTurnedOff); // M19: grey keys whose action is off
        var server = app.Services.GetRequiredService<DeckServer>();
        var host = new AgentHost(app, server, options);
        host.EditorPort = editorPort;

        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        app.Map("/deck", async ctx =>
        {
            if (!IsDeckPort(ctx, host)) { ctx.Response.StatusCode = 404; return; }
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            var remote = $"{ctx.Connection.RemoteIpAddress}:{ctx.Connection.RemotePort}";
            await server.RunSessionAsync(socket, remote, ctx.RequestAborted);
        });

        // Plain HTTP probe on the deck port: lets a deck check "is this my PC and is it reachable" before opening
        // a WebSocket (used for USB-vs-Wi-Fi choice). No secrets in here.
        app.MapGet("/info", (HttpContext ctx) => IsDeckPort(ctx, host)
            ? Json(new JsonObject { ["agentId"] = server.AgentId, ["name"] = options.AgentName, ["version"] = DeckServer.AgentVersion, ["protocols"] = new JsonArray(ProtocolInfo.Version) })
            : Results.NotFound());

        // Custom key pictures (protocol §5.1): GET /img/<sha256> with "Authorization: Kopche <deviceId> <token>".
        app.MapGet("/img/{hash}", (HttpContext ctx, string hash) =>
        {
            if (!IsDeckPort(ctx, host)) return Results.NotFound();
            var auth = ctx.Request.Headers.Authorization.ToString().Split(' ');
            if (auth is not ["Kopche", var id, var token] || server.Registry.Verify(id, token) != Devices.DeviceRegistry.Check.Ok) return Results.StatusCode(401);
            var path = server.Editor?.ImagePath(hash);
            if (path == null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            return Results.File(path, path.EndsWith(".png") ? "image/png" : "image/jpeg");
        });

        // M27: Twitch emote pictures for the chat tab, fetched once from Twitch and kept on this PC (same login as /img).
        var emotes = app.Services.GetRequiredService<Chat.EmoteCache>();
        app.MapGet("/emote/{id}", async (HttpContext ctx, string id) =>
        {
            if (!IsDeckPort(ctx, host)) return Results.NotFound();
            var auth = ctx.Request.Headers.Authorization.ToString().Split(' ');
            if (auth is not ["Kopche", var dev, var token] || server.Registry.Verify(dev, token) != Devices.DeviceRegistry.Check.Ok) return Results.StatusCode(401);
            var path = await emotes.GetAsync(id, ctx.RequestAborted);
            if (path == null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            return Results.File(path, "image/png");
        });

        if (editorPort != 0)
        {
            Editor.EditorWeb.Map(app, ctx => ctx.Connection.LocalPort == host.EditorPort, server, host._editorSecret);
            Editor.BackupWeb.Map(app, ctx => ctx.Connection.LocalPort == host.EditorPort, app.Services.GetRequiredService<Backup.BackupService>(), host._editorSecret);
            Editor.GuideWeb.Map(app, ctx => ctx.Connection.LocalPort == host.EditorPort, options.GuideDir);
            Editor.SettingsWeb.Map(app, ctx => ctx.Connection.LocalPort == host.EditorPort, app.Services.GetRequiredService<Editor.SettingsPage>(),
                locale => host.RequestRestart(locale, TimeSpan.FromMilliseconds(200)), host._editorSecret);
        }
        if (options.TestEndpoint) MapTestEndpoints(app, host);
        return host;
    }

    private static int FreeLoopbackPort()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static bool LoopbackPortFree(int port)
    {
        try
        {
            var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, port);
            l.Start();
            l.Stop();
            return true;
        }
        catch (System.Net.Sockets.SocketException) { return false; }
    }

    private static bool IsDeckPort(HttpContext ctx, AgentHost host) => ctx.Connection.LocalPort == host.Port;
    private static bool IsTestPort(HttpContext ctx, AgentHost host) => ctx.Connection.LocalPort == host.TestPort && IPAddress.IsLoopback(ctx.Connection.RemoteIpAddress!);

    private static void MapTestEndpoints(WebApplication app, AgentHost host)
    {
        var server = host.Server;
        var test = app.MapGroup("/test").AddEndpointFilter(async (ctx, next) =>
            IsTestPort(ctx.HttpContext, host) ? await next(ctx) : Results.NotFound());

        test.MapGet("/health", () => Json(new JsonObject
        {
            ["ok"] = true, ["version"] = DeckServer.AgentVersion, ["dryRun"] = host.Options.DryRun,
            ["port"] = host.Port, ["stateSeq"] = server.State.Seq, ["lastEvent"] = server.Events.Last,
            ["rescued"] = new JsonArray(host.Options.StartupRescues.Select(r => (JsonNode)new JsonObject
            {
                ["file"] = r.File, ["movedTo"] = r.MovedTo, ["line"] = r.Line, ["from"] = r.From, ["text"] = ConfigRescue.Text(r, "en"),
            }).ToArray()),
        }));

        test.MapGet("/sessions", () => Json(new JsonArray(server.Sessions.Select(s => (JsonNode)new JsonObject
        {
            ["sessionId"] = s.SessionId, ["deviceId"] = s.DeviceId, ["transport"] = s.Transport,
            ["remote"] = s.Remote, ["lastPing"] = s.LastPing?.ToString("O"),
        }).ToArray())));

        test.MapGet("/events", (long? since) => Json(new JsonArray(server.Events.Since(since ?? 0).Select(e => (JsonNode)new JsonObject
        {
            ["n"] = e.N, ["time"] = e.Time.ToString("O"), ["ms"] = Math.Round(e.ElapsedMs, 3), ["kind"] = e.Kind, ["data"] = e.Data.DeepClone(),
        }).ToArray())));

        // Force a state value: {"key":"audio.mic.muted","value":true}; {"key":"…","clear":true}; {"clearAll":true}.
        // The real source is ignored for that key until cleared. Key looks still go through KeyLooks (truth path).
        test.MapPost("/state", async (HttpRequest req) =>
        {
            var body = await JsonNode.ParseAsync(req.Body) as JsonObject;
            if (body?["clearAll"]?.GetValue<bool>() == true) { host.Hub.ClearOverrides(); return Json(new JsonObject { ["ok"] = true, ["seq"] = server.State.Seq }); }
            var text = body?["key"]?.GetValue<string>();
            if (text == null) return Results.BadRequest("need key (a state key like audio.mic.muted)");
            StateRef r;
            try { r = Expr.Parse(text) is var e && e.Refs().SingleOrDefault() is { Name: not null } one ? one : throw new ExprException("not a state key", 0); }
            catch (ExprException e) { return Results.BadRequest(e.Message); }
            if (body!["clear"]?.GetValue<bool>() == true) host.Hub.ClearOverride(r);
            else host.Hub.SetOverride(r, ToValue(body["value"]));
            return Json(new JsonObject { ["ok"] = true, ["seq"] = server.State.Seq });
        });

        // One state value read from the real source now, e.g. /read?key=pc.show('cpu').
        test.MapGet("/read", (string key) =>
        {
            try
            {
                var r = Expr.Parse(key).Refs().Single();
                return host.Hub.Check(r) is { } problem ? Results.BadRequest(problem) : Json(new JsonObject { ["key"] = key, ["value"] = FromValue(host.Hub.Read(r)) });
            }
            catch (Exception e) when (e is ExprException or InvalidOperationException) { return Results.BadRequest(e.Message); }
        });

        // Live values of every state key the layout uses (read from the real sources) + key looks.
        test.MapGet("/values", () =>
        {
            var values = new JsonObject();
            foreach (var r in host.Looks.UsedRefs().OrderBy(r => r.ToString()))
                values[r.ToString()] = FromValue(host.Hub.Read(r));
            var keys = new JsonObject();
            foreach (var (id, st) in server.State.Snapshot().Keys) keys[id] = st.Look;
            return Json(new JsonObject { ["values"] = values, ["keys"] = keys });
        });

        test.MapPost("/dry-run", (bool on) => { host.Options.DryRun = on; return Json(new JsonObject { ["dryRun"] = on }); });
        // Pairing without a camera: e2e opens the returned URI on the phone with `am start -d`.
        test.MapPost("/pairing", () => { var o = server.CreatePairingOffer(); return Json(new JsonObject { ["uri"] = o.Uri, ["expiresAt"] = o.ExpiresAt.ToString("O") }); });
        test.MapGet("/devices", () => Json(new JsonArray(server.Registry.All.Select(d => (JsonNode)new JsonObject
        {
            ["deviceId"] = d.DeviceId, ["name"] = d.Name, ["model"] = d.Model, ["lastSeen"] = d.LastSeen?.ToString("O"),
        }).ToArray())));
        test.MapPost("/revoke", (string deviceId) => Json(new JsonObject { ["removed"] = server.Revoke(deviceId) }));
        // Start with Windows: the same switch as the tray tick (only in a tray copy; 404 in headless runs).
        test.MapGet("/autostart", () => host.Services.GetService(typeof(Config.StartAtLogin)) is Config.StartAtLogin a
            ? Json(new JsonObject { ["on"] = a.IsOn }) : Results.NotFound());
        test.MapPost("/autostart", (bool on) =>
        {
            if (host.Services.GetService(typeof(Config.StartAtLogin)) is not Config.StartAtLogin a) return Results.NotFound();
            a.Set(on);
            return Json(new JsonObject { ["on"] = a.IsOn });
        });
        // Restore points (e2e): list, save, restore, export to / import from a file path on this PC.
        var backups = app.Services.GetRequiredService<Backup.BackupService>();
        test.MapGet("/backups", () => Json(new JsonObject { ["points"] = backups.List("en"), ["last"] = backups.LastRestore?.UndoPointId }));
        test.MapPost("/backups/save", async (string? name) => { var p = await backups.SaveNowAsync(name); return Json(new JsonObject { ["id"] = p.Id }); });
        test.MapPost("/backups/delete", (string id) => Json(new JsonObject { ["ok"] = backups.Delete(id) }));
        test.MapPost("/backups/scan", () => { backups.Scan(); return Json(new JsonObject { ["ok"] = true }); });
        test.MapPost("/backups/restore", async (string id) =>
        {
            try { var d = await backups.RestoreAsync(id, "en"); return Json(new JsonObject { ["ok"] = true, ["undo"] = d.UndoPointId }); }
            catch (Backup.BackupException e) { return Json(new JsonObject { ["ok"] = false, ["code"] = e.Code, ["message"] = e.Message }); }
        });
        test.MapPost("/backups/export", (string path, bool? points) => { backups.ExportTo(path, points == true); return Json(new JsonObject { ["ok"] = true }); });
        test.MapPost("/backups/import", async (string path) =>
        {
            try { var d = await backups.ImportAsync(Backup.BackupService.Open(File.ReadAllBytes(path))); return Json(new JsonObject { ["ok"] = true, ["undo"] = d.UndoPointId }); }
            catch (Backup.BackupException e) { return Json(new JsonObject { ["ok"] = false, ["code"] = e.Code, ["message"] = e.Message }); }
        });
        var autoCopy = app.Services.GetRequiredService<Backup.AutoCopy>();
        test.MapPost("/auto-copy", (string? folder) => { autoCopy.SetFolder(string.IsNullOrEmpty(folder) ? null : folder); return Json(new JsonObject { ["folder"] = autoCopy.Folder, ["lastFile"] = autoCopy.Current.LastFile }); });
        test.MapPost("/auto-copy/check", () => Json(new JsonObject { ["written"] = autoCopy.Check() }));
        test.MapGet("/editor",() => Json(new JsonObject { ["url"] = host.EditorUrl }));
        test.MapGet("/adb", () => Json(new JsonArray((host._app.Services.GetRequiredService<UsbHelper>().ReversedSerials).Select(s => (JsonNode)s!).ToArray())));
        // Restart: the same path as the tray item (a readable settings.json, then a new copy with the same options).
        test.MapPost("/restart", () => Json(host.RequestRestart("en", TimeSpan.FromMilliseconds(200)) is { } problem
            ? new JsonObject { ["ok"] = false, ["message"] = problem }
            : new JsonObject { ["ok"] = true, ["pid"] = Environment.ProcessId }));
        test.MapPost("/tray-picture", (string path) => host.TrayPicture is { } draw
            ? Json(new JsonObject { ["ok"] = draw(path) }) : Results.NotFound());
        test.MapPost("/tray-open", (string item) => host.TrayOpen is { } open
            ? Json(new JsonObject { ["ok"] = open(item) }) : Results.NotFound());
        test.MapGet("/process", () => Json(new JsonObject { ["pid"] = Environment.ProcessId, ["args"] = new JsonArray(Environment.GetCommandLineArgs().Skip(1).Select(a => (JsonNode)a!).ToArray()), ["editorPort"] = host.EditorPort }));
        test.MapPost("/quit", () => { _ = Task.Run(async () => { await Task.Delay(100); host.QuitRequested?.Invoke(); }); return Json(new JsonObject { ["ok"] = true }); });
        // M27 chat: no real Twitch; lines are sent here ({"user","text","color"?,"emotes"?,"me"?} or {"raw": "<twitch line>"}).
        var chat = app.Services.GetRequiredService<Chat.ChatHub>();
        test.MapPost("/chat/fake", () => { chat.UseFake(); return Json(new JsonObject { ["status"] = chat.Status }); });
        test.MapPost("/chat", async (HttpRequest req) =>
        {
            var b = await JsonNode.ParseAsync(req.Body) as JsonObject;
            var raw = b?["raw"]?.GetValue<string>() ?? Chat.TestLines.Message(b?["user"]?.GetValue<string>() ?? "viewer", b?["text"]?.GetValue<string>() ?? "",
                b?["color"]?.GetValue<string>(), b?["emotes"]?.GetValue<string>(), b?["me"]?.GetValue<bool>() == true, b?["id"]?.GetValue<string>());
            chat.Receive(raw);
            chat.Flush();
            return Json(new JsonObject { ["ok"] = true });
        });
        test.MapGet("/chat", () => Json(JsonNode.Parse(MessageCodec.Encode(chat.Snapshot()))!));
        test.MapPost("/reset", () => { server.Events.Clear(); return Json(new JsonObject { ["ok"] = true, ["lastEvent"] = server.Events.Last }); });
    }

    private static object? ToValue(JsonNode? n) => n switch
    {
        null => null,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<double>(out var d) => d,
        JsonValue v when v.TryGetValue<string>(out var s) => s == "unavailable" ? Unavailable.Value : s,
        _ => n.ToJsonString(),
    };

    private static JsonNode? FromValue(object? v) => v switch
    {
        null => null,
        Unavailable => JsonValue.Create("unavailable"),
        bool b => JsonValue.Create(b),
        double d => JsonValue.Create(d),
        int i => JsonValue.Create(i),
        _ => JsonValue.Create(v.ToString()),
    };

    private static IResult Json(JsonNode node) =>
        Results.Text(node.ToJsonString(new JsonSerializerOptions { WriteIndented = false }), "application/json");

    public async Task StartAsync(CancellationToken ct = default)
    {
        await _app.StartAsync(ct);
        var addresses = _app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
            .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses
            .Select(a => new Uri(a.Replace("0.0.0.0", "localhost").Replace("[::]", "localhost"))).ToList();
        Port = Options.Port != 0 ? Options.Port : addresses[0].Port;
        TestPort = Options.TestEndpoint ? (Options.TestPort != 0 ? Options.TestPort : addresses.Select(a => a.Port).Last(p => p != Port && p != EditorPort)) : 0;

        var log = _app.Services.GetRequiredService<ILogger<AgentHost>>();
        if (Options.Mdns)
        {
            try { _mdns = new MdnsAdvertiser(Options.AgentId, Options.AgentName, Port, log); }
            catch (Exception e) { log.LogWarning("mDNS advertising failed (decks can still connect by QR/IP): {Msg}", e.Message); }
        }
        _app.Services.GetRequiredService<UsbHelper>().Start(Port);
        void Reload(string why)
        {
            try
            {
                Server.ReplaceLayout(LayoutConfig.Load(Options.ConfigDir, generators: _app.Services.GetServices<IKeyGenerator>()));
                ConfigRescue.RememberLayout(Options.ConfigDir); // M18: a quiet last good copy
            }
            catch (Exception e) { log.LogWarning("Layout reload ({Why}) failed, keeping the last good layout: {Msg}", why, e.Message); }
        }
        _watcher = new ConfigWatcher(Options.ConfigDir, () => Reload("config files changed"));
        // Restore points (backups): watch the settings; a restore or import reloads everything at once and says so.
        var backups = _app.Services.GetRequiredService<Backup.BackupService>();
        // Settings page: a risky action switched on or off works at once; decks fetch the action list again.
        var settings = _app.Services.GetRequiredService<Editor.SettingsPage>();
        settings.RiskyChanged += (id, on) =>
        {
            Looks.Refresh(); // M19: keys with that action turn grey / normal at once
            Server.Notice("actions-changed", settings.NoticeText(id, on));
        };
        backups.Restored += done =>
        {
            Options.ReloadPortableSettings();
            Reload(done.Kind);
            Looks.Refresh();
            Server.Editor?.ClearUndo();
            Server.Notice("settings-restored", done.Kind == "merge"
                ? ("Keys were added from a settings file", "Добавени са бутони от файл с настройки", "Добавлены кнопки из файла настроек")
                : ("Settings were restored", "Настройките са възстановени", "Настройки восстановлены"));
        };
        backups.Start();
        _app.Services.GetRequiredService<Backup.AutoCopy>().Start();
        foreach (var g in _app.Services.GetServices<IKeyGenerator>()) g.Changed += () => Reload(g.Name + " changed");
        // A generator may have changed between the first layout build and the subscription above.
        if (_app.Services.GetServices<IKeyGenerator>().Any()) Reload("start");
        // Safety net (architecture §3.4): sources are event-driven; a slow re-read catches any missed event.
        _safetyNet = new Timer(_ => Hub.Poke(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
        log.LogInformation("Kopche agent {Version} listening on {Bind}:{Port} (test endpoint: {Test}, PC editor: {Editor})",
            DeckServer.AgentVersion, Options.BindAddress, Port, Options.TestEndpoint ? TestPort.ToString() : "off", EditorPort != 0 ? EditorPort.ToString() : "off");
    }

    public async Task StopAsync()
    {
        Server.CloseAll();
        // Let the close frames go out before Kestrel tears the connections down.
        var deadline = DateTime.UtcNow.AddMilliseconds(1500);
        while (Server.Sessions.Count > 0 && DateTime.UtcNow < deadline) await Task.Delay(50);
        await _app.StopAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _mdns?.Dispose();
        _watcher?.Dispose();
        _safetyNet?.Dispose();
        await _app.DisposeAsync();
    }
}
