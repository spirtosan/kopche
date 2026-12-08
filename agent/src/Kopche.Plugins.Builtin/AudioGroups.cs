using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Config;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;

namespace Kopche.Plugins.Builtin;

/// <summary>
/// Named app groups (audio-groups.json) and the mute rules (docs/plugins.md §3 Audio):
/// group toggle = any unmuted → mute all, else unmute all; sticky = apps that start later are muted the moment
/// they appear, until the group is unmuted; survives restarts (state.json). Also keeps apps-seen.json.
/// </summary>
public sealed class AudioGroups : IAudioGroups, IDisposable
{
    public const string SystemSounds = "system sounds";

    private readonly IAudioService _audio;
    private readonly ILogger _log;
    private readonly string _groupsFile, _stateFile, _seenFile;
    private readonly Lock _gate = new();
    private readonly FileSystemWatcher? _watcher;
    private readonly Timer _seenWriter;
    private Dictionary<string, HashSet<string>> _groups = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _stickyMuted = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>"Everything except group" modes that are on: group → apps Kopche muted for it (only those get unmuted).</summary>
    private readonly Dictionary<string, (bool sticky, HashSet<string> mutedByUs)> _except = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, JsonObject> _seen = new(StringComparer.OrdinalIgnoreCase);
    private bool _seenDirty;

    /// <summary>A Kopche-side mode changed (sticky on/off, groups file reloaded).</summary>
    public event Action? Changed;

    public AudioGroups(IAudioService audio, AgentOptions options, ILogger<AudioGroups> log)
    {
        _audio = audio;
        _log = log;
        _groupsFile = Path.Combine(options.ConfigDir, "audio-groups.json");
        _stateFile = Path.Combine(options.ConfigDir, "state.json");
        _seenFile = Path.Combine(options.ConfigDir, "apps-seen.json");
        LoadGroups();
        LoadState();
        LoadSeen();
        _seenWriter = new Timer(_ => WriteSeen(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
        if (Directory.Exists(options.ConfigDir))
        {
            _watcher = new FileSystemWatcher(options.ConfigDir, "audio-groups.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size, EnableRaisingEvents = true,
            };
            var debounce = new Timer(_ => { LoadGroups(); Changed?.Invoke(); });
            FileSystemEventHandler h = (_, _) => debounce.Change(300, Timeout.Infinite);
            _watcher.Changed += h; _watcher.Created += h; _watcher.Renamed += (s, e) => h(s, e);
        }
        audio.AppAppeared += OnAppAppeared;
        audio.Changed += RecordSeen;
        // Sticky modes from the last run apply to apps that are already playing now.
        foreach (var app in audio.Apps()) OnAppAppeared(app);
        RecordSeen();
    }

    public static string Normalize(string app)
    {
        var a = app.Trim().ToLowerInvariant();
        if (a == SystemSounds) return a;
        return a.EndsWith(".exe") ? a : a + ".exe";
    }

    public bool Exists(string group) { lock (_gate) return _groups.ContainsKey(group); }

    /// <summary>Group names from audio-groups.json (editor choices).</summary>
    public IReadOnlyList<string> GroupNames { get { lock (_gate) return _groups.Keys.Order().ToList(); } }

    /// <summary>Apps that ever played sound: process name → friendly name (editor choices).</summary>
    public IReadOnlyList<(string App, string? Name)> SeenApps
    {
        get { lock (_gate) return _seen.Select(p => (p.Key, p.Value["name"]?.GetValue<string>())).OrderBy(p => p.Item2 ?? p.Key).ToList(); }
    }

    public bool? HasApp(string group, string app)
    {
        lock (_gate) return _groups.TryGetValue(group, out var g) ? g.Contains(Normalize(app)) : null;
    }

    private HashSet<string> AppsOf(string group)
    {
        lock (_gate)
            return _groups.TryGetValue(group, out var g) ? g : throw new ActionException("audio.group-not-found", $"'{group}' (audio-groups.json)");
    }

    // ---------- state ----------

    /// <summary>Group is muted: sticky-muted, or it has playing apps and all of them are muted. Null = unknown group.</summary>
    public bool? IsMuted(string group)
    {
        HashSet<string> apps;
        lock (_gate)
        {
            if (!_groups.TryGetValue(group, out apps!)) return null;
            if (_stickyMuted.Contains(group)) return true;
        }
        var playing = _audio.Apps().Where(a => apps.Contains(a.App)).ToList();
        return playing.Count > 0 && playing.All(a => a.Muted);
    }

    /// <summary>"Everything except group" is on: sticky mode, or non-sticky mode with all other apps still muted.</summary>
    public bool? IsExceptMuted(string group)
    {
        HashSet<string> apps;
        lock (_gate)
        {
            if (!_groups.TryGetValue(group, out apps!)) return null;
            if (!_except.TryGetValue(group, out var mode)) return false;
            if (mode.sticky) return true;
        }
        return _audio.Apps().Where(a => !apps.Contains(a.App) && a.App != SystemSounds).All(a => a.Muted);
    }

    // ---------- actions ----------

    /// <summary>value null = toggle (any unmuted → mute all, else unmute all).</summary>
    public bool SetGroupMute(string group, bool? value, bool sticky)
    {
        var apps = AppsOf(group);
        var playing = _audio.Apps().Where(a => apps.Contains(a.App)).ToList();
        var mute = value ?? (IsMuted(group) != true);
        foreach (var a in playing) _audio.SetAppMute(a.App, mute);
        lock (_gate)
        {
            if (mute && sticky) _stickyMuted.Add(group); else _stickyMuted.Remove(group);
        }
        SaveState();
        Changed?.Invoke();
        _log.LogInformation("Group {Group} {Action} ({N} playing apps, sticky {Sticky})", group, mute ? "muted" : "unmuted", playing.Count, mute && sticky);
        return mute;
    }

    public bool SetMuteExcept(string group, bool? value, bool sticky)
    {
        var apps = AppsOf(group);
        var on = value ?? (IsExceptMuted(group) != true);
        if (on)
        {
            var mutedByUs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in _audio.Apps().Where(a => !apps.Contains(a.App) && a.App != SystemSounds))
            {
                if (a.Muted) continue; // muted by the user before: leave it muted afterwards too
                if (_audio.SetAppMute(a.App, true)) mutedByUs.Add(a.App);
            }
            lock (_gate)
            {
                if (_except.TryGetValue(group, out var old)) mutedByUs.UnionWith(old.mutedByUs);
                _except[group] = (sticky, mutedByUs);
            }
        }
        else
        {
            HashSet<string> toUnmute;
            lock (_gate)
            {
                toUnmute = _except.TryGetValue(group, out var mode) ? mode.mutedByUs : [];
                _except.Remove(group);
            }
            foreach (var app in toUnmute) _audio.SetAppMute(app, false);
        }
        SaveState();
        Changed?.Invoke();
        _log.LogInformation("Everything except {Group}: {State}", group, on ? "muted" : "back on");
        return on;
    }

    private void OnAppAppeared(AudioApp app)
    {
        if (app.App == SystemSounds) return;
        bool mute = false, record = false;
        lock (_gate)
        {
            foreach (var g in _stickyMuted)
                if (_groups.TryGetValue(g, out var apps) && apps.Contains(app.App)) mute = true;
            foreach (var (g, mode) in _except)
                if (mode.sticky && _groups.TryGetValue(g, out var apps) && !apps.Contains(app.App))
                {
                    mute = true;
                    if (!app.Muted) { mode.mutedByUs.Add(app.App); record = true; }
                }
        }
        if (!mute || app.Muted) return;
        _audio.SetAppMute(app.App, true);
        _log.LogInformation("Sticky mute: {App} started and was muted", app.App);
        if (record) SaveState();
    }

    // ---------- files ----------

    private void LoadGroups()
    {
        try
        {
            if (!File.Exists(_groupsFile)) return;
            var root = JsonNode.Parse(File.ReadAllText(_groupsFile), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var groups = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, g) in root?["groups"] as JsonObject ?? [])
                groups[id] = new HashSet<string>((g?["apps"] as JsonArray ?? []).Select(a => Normalize(a!.GetValue<string>())), StringComparer.OrdinalIgnoreCase);
            lock (_gate) _groups = groups;
            _log.LogInformation("Audio groups loaded: {Groups}", string.Join(", ", groups.Keys));
        }
        catch (Exception e) { _log.LogWarning("audio-groups.json not loaded, keeping the last good groups: {Msg}", e.Message); }
    }

    private void LoadState()
    {
        try
        {
            if (!File.Exists(_stateFile)) return;
            var audio = JsonNode.Parse(File.ReadAllText(_stateFile))?["audio"];
            foreach (var g in audio?["stickyMuted"] as JsonArray ?? []) _stickyMuted.Add(g!.GetValue<string>());
            foreach (var (g, m) in audio?["except"] as JsonObject ?? [])
                _except[g] = (m?["sticky"]?.GetValue<bool>() ?? true,
                    new HashSet<string>((m?["mutedByUs"] as JsonArray ?? []).Select(a => a!.GetValue<string>()), StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception e) { _log.LogWarning("state.json not loaded: {Msg}", e.Message); }
    }

    private void SaveState()
    {
        JsonObject root;
        lock (_gate)
        {
            var except = new JsonObject();
            foreach (var (g, m) in _except)
                except[g] = new JsonObject { ["sticky"] = m.sticky, ["mutedByUs"] = new JsonArray(m.mutedByUs.Select(a => (JsonNode)a!).ToArray()) };
            root = new JsonObject
            {
                ["audio"] = new JsonObject { ["stickyMuted"] = new JsonArray(_stickyMuted.Select(g => (JsonNode)g!).ToArray()), ["except"] = except },
            };
        }
        try { WriteAtomic(_stateFile, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception e) { _log.LogWarning("state.json not saved: {Msg}", e.Message); }
    }

    private void LoadSeen()
    {
        try
        {
            if (!File.Exists(_seenFile)) return;
            foreach (var (app, info) in JsonNode.Parse(File.ReadAllText(_seenFile))?["apps"] as JsonObject ?? [])
                if (info is JsonObject o) _seen[app] = (JsonObject)o.DeepClone();
        }
        catch (Exception e) { _log.LogWarning("apps-seen.json not loaded: {Msg}", e.Message); }
    }

    /// <summary>Every app that ever played sound (picker source "seen before"). Written at most every 10 s.</summary>
    private void RecordSeen()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var a in _audio.Apps())
        {
            if (a.App == SystemSounds) continue;
            lock (_gate)
            {
                if (_seen.TryGetValue(a.App, out var old) && old["lastSeen"]?.GetValue<DateTimeOffset>() is { } t && now - t < TimeSpan.FromHours(1)) continue;
                _seen[a.App] = new JsonObject { ["exePath"] = a.ExePath, ["name"] = a.DisplayName, ["lastSeen"] = now };
                _seenDirty = true;
            }
        }
    }

    private void WriteSeen()
    {
        JsonObject root;
        lock (_gate)
        {
            if (!_seenDirty) return;
            _seenDirty = false;
            var apps = new JsonObject();
            foreach (var (k, v) in _seen.OrderBy(p => p.Key)) apps[k] = v.DeepClone();
            root = new JsonObject { ["apps"] = apps };
        }
        try { WriteAtomic(_seenFile, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception e) { _log.LogWarning("apps-seen.json not saved: {Msg}", e.Message); }
    }

    private static void WriteAtomic(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, file, overwrite: true);
    }

    public void Dispose()
    {
        _audio.AppAppeared -= OnAppAppeared;
        _audio.Changed -= RecordSeen;
        _watcher?.Dispose();
        _seenWriter.Dispose();
        WriteSeen();
    }
}
