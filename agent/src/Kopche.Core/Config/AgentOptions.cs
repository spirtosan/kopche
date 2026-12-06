using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kopche.Core.Config;

/// <summary>Runtime options: settings.json merged with command-line overrides.</summary>
public sealed class AgentOptions
{
    /// <summary>Folder with settings.json, layouts/, recipes/ … (default %APPDATA%\Kopche).</summary>
    public required string ConfigDir { get; init; }

    public const int DefaultPort = 48200;
    public int Port { get; set; } = DefaultPort;
    public bool TestEndpoint { get; set; }
    public int TestPort { get; set; } = 48201;
    /// <summary>PC editor web page (M8), loopback only (settings.json "editor": { "enabled", "port" }). Port 0 = any free port.</summary>
    public bool EditorWeb { get; set; } = true;
    public int EditorPort { get; set; }
    /// <summary>After "Restart Kopche": the old copy's editor port (used when free) and secret, so an open page keeps working.</summary>
    public int? PreferredEditorPort { get; set; }
    public string? EditorSecret { get; set; }
    /// <summary>The user guide pages (docs/guide, shipped in guide next to the exe; M14).</summary>
    public string GuideDir { get; set; } = Path.Combine(AppContext.BaseDirectory, "guide");
    /// <summary>settings.json "language": auto (follow Windows / the browser) or en, bg, ru — tray and PC editor page.</summary>
    public string Language { get; set; } = "auto";
    public bool DryRun { get; set; }
    /// <summary>Stable id of this agent (agent.json), sent in hello, QR and mDNS.</summary>
    public string AgentId { get; set; } = Guid.NewGuid().ToString();
    /// <summary>Advertise via mDNS (off in unit tests).</summary>
    public bool Mdns { get; set; } = true;
    /// <summary>Run adb reverse for USB-connected phones automatically.</summary>
    public bool AutoAdbReverse { get; set; } = true;
    public string? AdbPath { get; set; }
    public int HeartbeatIntervalMs { get; set; } = 3000;
    public int HeartbeatTimeoutMs { get; set; } = 2000;
    public string AgentName { get; set; } = Environment.MachineName;
    /// <summary>Bind address for the deck server. Tests use 127.0.0.1.</summary>
    public string BindAddress { get; set; } = "0.0.0.0";
    public TimeSpan HandshakeTimeout { get; set; } = TimeSpan.FromSeconds(5);
    /// <summary>settings.json plugins.enabled: opt-in/out per action id (risky ones are off by default).</summary>
    public Dictionary<string, bool> PluginsEnabled { get; } = new(StringComparer.Ordinal);
    /// <summary>settings.json audio.speakers / audio.mic: devices that "speakers"/"mic" mean (null = Windows default).</summary>
    public List<string>? SpeakerDevices { get; set; }
    public List<string>? MicDevices { get; set; }
    /// <summary>settings.json obs.*. Password null = read it from OBS's own obs-websocket config on this PC.</summary>
    public bool ObsEnabled { get; set; } = true;
    public string ObsHost { get; set; } = "127.0.0.1";
    public int ObsPort { get; set; } = 4455;
    public string? ObsPassword { get; set; }
    /// <summary>settings.json obs.roles: which OBS scene plays which part in Go live / BRB (starting, main, brb, ending).</summary>
    public Dictionary<string, string> ObsRoles { get; set; } = new(StringComparer.Ordinal);
    /// <summary>M27: settings.json chat.twitch — the Twitch channel the chat tab reads (null = none).</summary>
    public string? TwitchChannel { get; set; }
    /// <summary>M27: the chat channel changed (Settings page, restore, import): the chat tab follows.</summary>
    public event Action? ChatSettingsChanged;

    /// <summary>How often to retry while OBS is closed.</summary>
    public TimeSpan ObsRetry { get; set; } = TimeSpan.FromSeconds(5);
    /// <summary>OBS sends no event when scenes are dragged into a new order, so the scene list (only) is re-read this often.</summary>
    public TimeSpan ObsSceneCheck { get; set; } = TimeSpan.FromSeconds(5);

    public static string DefaultConfigDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Kopche");

    public string LogsDir => Path.Combine(ConfigDir, "logs");

    /// <summary>M18: files that were broken at start-up and moved aside (the tray says so).</summary>
    public List<ConfigRescue.Rescued> StartupRescues { get; } = [];

    /// <summary>Reads settings.json (if present) into these options. Unknown fields are ignored; wrong types throw.</summary>
    public void LoadSettingsFile(string? path = null)
    {
        var file = path ?? Path.Combine(ConfigDir, "settings.json");
        if (!File.Exists(file)) return;
        var node = JsonNode.Parse(File.ReadAllText(file), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (node is not JsonObject o) return;
        Port = o["port"]?.GetValue<int>() ?? Port;
        TestEndpoint = o["testEndpoint"]?.GetValue<bool>() ?? TestEndpoint;
        TestPort = o["testPort"]?.GetValue<int>() ?? TestPort;
        EditorWeb = o["editor"]?["enabled"]?.GetValue<bool>() ?? EditorWeb;
        EditorPort = o["editor"]?["port"]?.GetValue<int>() ?? EditorPort;
        Language = o["language"]?.GetValue<string>() is { } lang && Kopche.Core.Actions.Lang.All.Contains(lang) ? lang : "auto";
        DryRun = o["dryRun"]?.GetValue<bool>() ?? DryRun;
        AutoAdbReverse = o["autoAdbReverse"]?.GetValue<bool>() ?? AutoAdbReverse;
        AdbPath = o["adbPath"]?.GetValue<string?>() ?? AdbPath;
        if (o["plugins"]?["enabled"] is JsonObject enabled)
            foreach (var (id, v) in enabled)
                if (v is JsonValue jv && jv.TryGetValue<bool>(out var on)) PluginsEnabled[id] = on;
        if (o["audio"]?["speakers"] is JsonArray sp) SpeakerDevices = sp.Select(n => n!.GetValue<string>()).ToList();
        if (o["audio"]?["mic"] is JsonArray mc) MicDevices = mc.Select(n => n!.GetValue<string>()).ToList();
        if (o["obs"] is JsonObject obs)
        {
            ObsEnabled = obs["enabled"]?.GetValue<bool>() ?? ObsEnabled;
            ObsHost = obs["host"]?.GetValue<string>() ?? ObsHost;
            ObsPort = obs["port"]?.GetValue<int>() ?? ObsPort;
            ObsPassword = obs["password"]?.GetValue<string?>() ?? ObsPassword;
            if (obs["roles"] is JsonObject roles)
                foreach (var (role, scene) in roles)
                    if (scene?.GetValue<string>() is { Length: > 0 } s) ObsRoles[role] = s;
        }
        TwitchChannel = ReadTwitch(o);
        if (o["heartbeat"] is JsonObject hb)
        {
            HeartbeatIntervalMs = hb["intervalMs"]?.GetValue<int>() ?? HeartbeatIntervalMs;
            HeartbeatTimeoutMs = hb["timeoutMs"]?.GetValue<int>() ?? HeartbeatTimeoutMs;
        }
    }

    /// <summary>
    /// After a restore or import: the settings that can change while running (which risky actions are on, which
    /// devices "speakers" / "mic" mean). The rest (language, port…) takes effect at the next start.
    /// </summary>
    public void ReloadPortableSettings()
    {
        var file = Path.Combine(ConfigDir, "settings.json");
        JsonObject? o = null;
        try { if (File.Exists(file)) o = JsonNode.Parse(File.ReadAllText(file), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject; }
        catch (JsonException) { return; }
        ConfigRescue.Remember(ConfigDir, "settings.json");
        PluginsEnabled.Clear();
        if (o?["plugins"]?["enabled"] is JsonObject enabled)
            foreach (var (id, v) in enabled)
                if (v is JsonValue jv && jv.TryGetValue<bool>(out var on)) PluginsEnabled[id] = on;
        SpeakerDevices = o?["audio"]?["speakers"] is JsonArray sp ? sp.Select(n => n!.GetValue<string>()).ToList() : null;
        MicDevices = o?["audio"]?["mic"] is JsonArray mc ? mc.Select(n => n!.GetValue<string>()).ToList() : null;
        var twitch = ReadTwitch(o);
        if (twitch != TwitchChannel) { TwitchChannel = twitch; ChatSettingsChanged?.Invoke(); }
    }

    /// <summary>chat.twitch as a Twitch login ("" or a wrong name = none).</summary>
    private static string? ReadTwitch(JsonObject? o) =>
        o?["chat"]?["twitch"] is JsonValue v && v.TryGetValue<string>(out var s) && Chat.TwitchIrc.NormalizeChannel(s) is { Length: > 0 } c ? c : null;

    /// <summary>M20: the OBS connection was changed on the Settings page; the OBS client connects again with it.</summary>
    public event Action? ObsSettingsChanged;

    /// <summary>M20: reads the given obs fields (enabled, host, port, password) from settings.json again and tells the
    /// OBS client. Only those: the others may come from the command line or a test.</summary>
    public void ReloadObsSettings(IReadOnlyCollection<string> fields)
    {
        var file = Path.Combine(ConfigDir, "settings.json");
        JsonObject? obs = null;
        try { if (File.Exists(file)) obs = (JsonNode.Parse(File.ReadAllText(file), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject)?["obs"] as JsonObject; }
        catch (JsonException) { return; }
        if (fields.Contains("enabled")) ObsEnabled = obs?["enabled"] is JsonValue e && e.TryGetValue<bool>(out var en) ? en : true;
        if (fields.Contains("host")) ObsHost = obs?["host"] is JsonValue h && h.TryGetValue<string>(out var host) && host.Length > 0 ? host : "127.0.0.1";
        if (fields.Contains("port")) ObsPort = obs?["port"] is JsonValue p && p.TryGetValue<int>(out var port) ? port : 4455;
        if (fields.Contains("password")) ObsPassword = obs?["password"] is JsonValue pw && pw.TryGetValue<string>(out var pass) && pass.Length > 0 ? pass : null;
        ObsSettingsChanged?.Invoke();
    }

    /// <summary>Copies example configs into an empty config folder (first run).</summary>
    public void SeedDefaults(string defaultsDir)
    {
        Directory.CreateDirectory(ConfigDir);
        if (!Directory.Exists(defaultsDir)) return;
        foreach (var src in Directory.EnumerateFiles(defaultsDir, "*.json", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(defaultsDir, src);
            var dst = Path.Combine(ConfigDir, rel);
            if (File.Exists(dst)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(src, dst);
        }
    }
}
