using System.Diagnostics;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Config;
using Kopche.Core.Editor;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;

namespace Kopche.Plugins.Obs;

/// <summary>OBS's "Application Audio Capture" source: one program's sound, matched by its .exe (M23).</summary>
public static class AppCapture
{
    public const string Kind = "wasapi_process_output_capture";

    /// <summary>OBS's <c>window</c> setting is "title:class:exe" (":" written as #3A, "#" as #22): the exe part.</summary>
    public static string? ExeOf(string? window)
    {
        if (string.IsNullOrEmpty(window)) return null;
        var exe = window.Split(':')[^1].Replace("#3A", ":").Replace("#22", "#");
        return exe.Length > 0 ? exe : null;
    }

    /// <summary>Matches the program by its .exe only (OBS "priority" 2), so it works before the program runs and
    /// whatever its window is called. Checked with real OBS: a source made this way picks up the program when it starts.</summary>
    public static JsonObject SettingsFor(string exe) => new() { ["window"] = "::" + exe.Replace("#", "#22").Replace(":", "#3A"), ["priority"] = 2 };

    /// <summary>"Discord", "discord.EXE", "C:\…\Discord.exe" → "Discord.exe"; null when it is not a program name.</summary>
    public static string? Normal(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var file = name.Trim().Trim('"').Replace('/', '\\');
        file = file[(file.LastIndexOf('\\') + 1)..];
        if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file += ".exe";
        if (file.Length < 5 || file.Length > 100 || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        return file[..^4] + ".exe";
    }
}

/// <summary>
/// M23: "Mute on stream" per program, and "Create OBS audio sources for me": an Application Audio Capture for each
/// chosen program in every scene, then Desktop Audio muted (not deleted) so nothing is heard twice. Undo takes all of
/// it back. Programs come from: the ones with a window now (silent or not), a short ready list, or a typed / browsed
/// .exe name — none of them has to run or make sound.
/// </summary>
public sealed class ObsAppAudio(ObsClient obs, ObsSources sources, ILogger<ObsAppAudio> log)
{
    public sealed record App(string Exe, string Name, string Icon);

    /// <summary>The ready list: programs people often want on (or off) the stream.</summary>
    public static readonly App[] Ready =
    [
        new("Discord.exe", "Discord", "headset_mic"),
        new("Spotify.exe", "Spotify", "music_note"),
        new("chrome.exe", "Google Chrome", "public"),
        new("msedge.exe", "Microsoft Edge", "public"),
        new("firefox.exe", "Firefox", "public"),
        new("opera.exe", "Opera / Opera GX", "public"),
        new("brave.exe", "Brave", "public"),
        new("ms-teams.exe", "Microsoft Teams", "groups"),
        new("Zoom.exe", "Zoom", "videocam"),
        new("vlc.exe", "VLC", "movie"),
        new("ts3client_win64.exe", "TeamSpeak 3", "headset_mic"),
        new("Telegram.exe", "Telegram", "send"),
    ];

    /// <summary>Programs that never make stream sound worth catching (the shell, OBS, Kopche itself).</summary>
    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "ApplicationFrameHost.exe", "TextInputHost.exe", "SystemSettings.exe", "ShellExperienceHost.exe",
        "SearchHost.exe", "StartMenuExperienceHost.exe", "obs64.exe", "Kopche.Agent.exe", "WindowsTerminal.exe", "conhost.exe",
    };

    public sealed record Undo(DateTimeOffset At, IReadOnlyList<string> Created, IReadOnlyDictionary<string, bool> DesktopWasMuted,
        IReadOnlyDictionary<string, string?> SlotsBefore);

    private readonly SemaphoreSlim _busy = new(1, 1);
    private Undo? _undo;

    /// <summary>The last "Create" (kept until undone or the agent restarts).</summary>
    public Undo? LastUndo => _undo;

    /// <summary>The OBS source that captures this program, if there is one.</summary>
    public string? SourceFor(string exe) =>
        obs.Inputs?.FirstOrDefault(i => i.Exe != null && string.Equals(i.Exe, exe, StringComparison.OrdinalIgnoreCase))?.Name;

    /// <summary>Every capture of the whole PC's sound: Desktop Audio (Settings → Audio) and "Audio Output Capture" sources in scenes.</summary>
    public IReadOnlyList<string> DesktopCaptures() =>
        (obs.Inputs ?? []).Where(i => i.Kind.StartsWith(DesktopKind, StringComparison.Ordinal)).Select(i => i.Name).ToList();

    public const string DesktopKind = "wasapi_output_capture";

    public static string NameOf(string exe) =>
        Ready.FirstOrDefault(a => string.Equals(a.Exe, exe, StringComparison.OrdinalIgnoreCase))?.Name ?? exe[..^4];

    /// <summary>Guide pictures (--demo): a fixed "running now" list instead of this PC's own programs.</summary>
    public static IReadOnlyList<App>? DemoRunning { get; set; }

    /// <summary>Programs with a window now (one per .exe), silent or not. Window titles are not read (they can be private).</summary>
    public static IReadOnlyList<App> Running()
    {
        if (DemoRunning != null) return DemoRunning;
        return RunningNow();
    }

    private static IReadOnlyList<App> RunningNow()
    {
        var self = Environment.ProcessId;
        var list = new Dictionary<string, App>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == self || p.MainWindowHandle == IntPtr.Zero) continue;
                    var exe = p.ProcessName + ".exe";
                    if (Skip.Contains(exe) || list.ContainsKey(exe)) continue;
                    string? name = null;
                    try { name = p.MainModule?.FileVersionInfo.FileDescription; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                    var ready = Ready.FirstOrDefault(a => string.Equals(a.Exe, exe, StringComparison.OrdinalIgnoreCase));
                    list[exe] = new App(exe, ready?.Name ?? (string.IsNullOrWhiteSpace(name) ? p.ProcessName : name.Trim()), ready?.Icon ?? "apps");
                }
                catch (InvalidOperationException) { } // it just ended
            }
        }
        return list.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Adds an Application Audio Capture for each program that has none yet (in every scene), then mutes Desktop
    /// Audio. Returns the new source names. Something fails half-way → what was done is taken back.
    /// </summary>
    public async Task<IReadOnlyList<string>> CreateAsync(IEnumerable<string> apps, bool muteDesktop, string? locale, CancellationToken ct)
    {
        if (!obs.IsConnected) throw new ActionException("obs.not-running", "OBS is not running.");
        var exes = apps.Select(AppCapture.Normal).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(e => SourceFor(e) == null).ToList();
        await _busy.WaitAsync(ct);
        var created = new List<string>();
        var desktopBefore = new Dictionary<string, bool>(StringComparer.Ordinal);
        var slotsBefore = new Dictionary<string, string?>(StringComparer.Ordinal);
        try
        {
            var scenes = (obs.Scenes ?? []).Select(s => s.Name).ToList();
            var first = obs.Scene ?? scenes.FirstOrDefault() ?? throw new ActionException("obs.not-found", "OBS has no scene.");
            var taken = new HashSet<string>((obs.Inputs ?? []).Select(i => i.Name).Concat(scenes), StringComparer.Ordinal);
            foreach (var exe in exes)
            {
                var name = FreeName($"{NameOf(exe)} {Lang.Pick(locale, ("(app sound)", "(звук на програмата)", "(звук приложения)"))}", taken);
                await obs.RequestAsync("CreateInput", new JsonObject
                {
                    ["sceneName"] = first, ["inputName"] = name, ["inputKind"] = AppCapture.Kind,
                    ["inputSettings"] = AppCapture.SettingsFor(exe), ["sceneItemEnabled"] = true,
                }, ct);
                created.Add(name);
                foreach (var scene in scenes.Where(s => s != first))
                    await obs.RequestAsync("CreateSceneItem", new JsonObject { ["sceneName"] = scene, ["sourceName"] = name, ["sceneItemEnabled"] = true }, ct);
                // The private keys' source slots: Discord and the music player, when not chosen yet.
                var slot = exe.Equals("Discord.exe", StringComparison.OrdinalIgnoreCase) ? "discord"
                    : exe.Equals("Spotify.exe", StringComparison.OrdinalIgnoreCase) ? "music" : null;
                if (slot != null && sources.Get(slot).Source == null) slotsBefore[slot] = null;
            }
            if (muteDesktop && created.Count > 0)
            {
                foreach (var desktop in DesktopCaptures())
                {
                    var was = (await obs.RequestAsync("GetInputMute", new JsonObject { ["inputName"] = desktop }, ct))?["inputMuted"]?.GetValue<bool>() ?? false;
                    desktopBefore[desktop] = was;
                    if (!was) await obs.RequestAsync("SetInputMute", new JsonObject { ["inputName"] = desktop, ["inputMuted"] = true }, ct);
                }
            }
            if (slotsBefore.Count > 0)
            {
                await obs.WaitForAsync(() => created.All(n => obs.Inputs?.Any(i => i.Name == n) == true), TimeSpan.FromSeconds(3), ct);
                foreach (var slot in slotsBefore.Keys)
                {
                    var exe = slot == "discord" ? "Discord.exe" : "Spotify.exe";
                    if (created.FirstOrDefault(n => obs.Inputs?.FirstOrDefault(i => i.Name == n)?.Exe?.Equals(exe, StringComparison.OrdinalIgnoreCase) == true) is { } src)
                        sources.Set(slot, src);
                }
            }
            _undo = created.Count > 0 ? new Undo(DateTimeOffset.Now, created, desktopBefore, slotsBefore) : _undo;
            log.LogInformation("OBS: added app sound sources {Sources}; Desktop Audio muted: {Desktop}", string.Join(", ", created), string.Join(", ", desktopBefore.Keys));
            return created;
        }
        catch (Exception e) when (e is ActionException or OperationCanceledException)
        {
            log.LogWarning("OBS: adding app sound sources failed ({Msg}); taking back what was added", e.Message);
            await TakeBackAsync(new Undo(DateTimeOffset.Now, created, desktopBefore, slotsBefore), CancellationToken.None);
            throw;
        }
        finally { _busy.Release(); }
    }

    /// <summary>Takes the last "Create" back: its sources removed, Desktop Audio and the slots as they were.</summary>
    public async Task<bool> UndoAsync(CancellationToken ct)
    {
        if (_undo is not { } u) return false;
        if (!obs.IsConnected) throw new ActionException("obs.not-running", "OBS is not running.");
        await _busy.WaitAsync(ct);
        try
        {
            await TakeBackAsync(u, ct);
            _undo = null;
            log.LogInformation("OBS: app sound sources taken back ({Sources})", string.Join(", ", u.Created));
            return true;
        }
        finally { _busy.Release(); }
    }

    private async Task TakeBackAsync(Undo u, CancellationToken ct)
    {
        foreach (var (slot, before) in u.SlotsBefore)
            try { sources.Set(slot, before); } catch (EditException) { }
        // OBS keeps a source that is still in a scene (RemoveInput answers OK and does nothing), so its scene items go
        // first: the last one going removes the source. RemoveInput after that is for one in no scene at all.
        var created = u.Created.ToHashSet(StringComparer.Ordinal);
        foreach (var scene in obs.Scenes ?? [])
            try
            {
                var items = (await obs.RequestAsync("GetSceneItemList", new JsonObject { ["sceneName"] = scene.Name }, ct))?["sceneItems"] as JsonArray ?? [];
                foreach (var item in items.OfType<JsonObject>().Where(i => created.Contains(i["sourceName"]?.GetValue<string>() ?? "")))
                    await obs.RequestAsync("RemoveSceneItem", new JsonObject { ["sceneName"] = scene.Name, ["sceneItemId"] = item["sceneItemId"]!.GetValue<int>() }, ct);
            }
            catch (ActionException e) { log.LogWarning("OBS: could not take app sound sources out of {Scene}: {Error}", scene.Name, e.Message); }
        foreach (var name in u.Created)
            try { await obs.RequestAsync("RemoveInput", new JsonObject { ["inputName"] = name }, ct); }
            catch (ActionException) { } // gone already with its last scene item
        foreach (var (desktop, was) in u.DesktopWasMuted)
            try { await obs.RequestAsync("SetInputMute", new JsonObject { ["inputName"] = desktop, ["inputMuted"] = was }, ct); } catch (ActionException) { }
    }

    private static string FreeName(string name, HashSet<string> taken)
    {
        var n = name;
        for (var i = 2; taken.Contains(n); i++) n = $"{name} {i}";
        taken.Add(n);
        return n;
    }
}

/// <summary>
/// obs.app.mute — "Mute on stream": mutes the OBS source that captures this program (its Application Audio Capture),
/// so the stream does not hear it while you still do. (audio.app.mute mutes the program in Windows: for you too.)
/// </summary>
public sealed class ObsAppMutePlugin(ObsClient obs, ObsAppAudio apps) : ObsAction(obs, "obs.app.mute")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var exe = AppCapture.Normal(Param.String(step, "app")) ?? throw Param.Invalid("app", "a program name like Discord.exe");
        if (!Obs.IsConnected) throw new ActionException("obs.not-running", "OBS is not running.");
        var source = apps.SourceFor(exe) ?? throw new ActionException("obs.not-found",
            $"OBS has no sound source for {exe}. OBS setup → \"Create OBS audio sources for me\" adds one.");
        var value = Param.Toggle(step, "value", out var toggle);
        if (toggle)
            value = !(await Obs.RequestAsync("GetInputMute", new JsonObject { ["inputName"] = source }, ct))!["inputMuted"]!.GetValue<bool>();
        await Obs.RequestAsync("SetInputMute", new JsonObject { ["inputName"] = source, ["inputMuted"] = value }, ct);
        await ConfirmAsync(() => Obs.InputMuted.TryGetValue(source, out var m) && m == value, ct);
        return StepResult.Success;
    }
}

/// <summary><c>obs.apps</c>: the programs OBS has a sound source for (for "Mute on stream"), then the ready list.</summary>
public sealed class ObsAppsOptions(ObsClient obs) : IOptionsSource
{
    public string Id => "obs.apps";

    public Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct)
    {
        var captured = (obs.Inputs ?? []).Where(i => i.Exe != null).Select(i => new OptionItem(i.Exe!, $"{ObsAppAudio.NameOf(i.Exe!)} · {i.Name}"));
        var ready = ObsAppAudio.Ready.Select(a => new OptionItem(a.Exe, a.Name));
        return Task.FromResult<IReadOnlyList<OptionItem>>(captured.Concat(ready).DistinctBy(o => o.Value, StringComparer.OrdinalIgnoreCase).ToList());
    }
}

/// <summary>
/// The editors' "Program sounds for the stream" part (section <c>obs.appaudio</c>). <c>section</c> answers
/// <c>{ connected, apps[]{exe, name, icon, running, ready, source?}, desktop[]{name, muted}, undo?{at, sources[]} }</c>;
/// <c>section-change</c> takes <c>{ action: create, apps: [exe…], muteDesktop }</c> (answer <c>created[]</c>) or
/// <c>{ action: undo }</c>. The editors ask "I will add these sources and mute Desktop Audio" before create.
/// </summary>
public sealed class ObsAppAudioSection(ObsClient obs, ObsAppAudio apps) : IEditorSection
{
    public string Id => "obs.appaudio";

    public JsonObject Get(string? locale, ILayoutStore layout)
    {
        var running = obs.IsConnected ? ObsAppAudio.Running() : [];
        var all = running.Select(a => (app: a, run: true))
            .Concat(ObsAppAudio.Ready.Where(r => running.All(a => !a.Exe.Equals(r.Exe, StringComparison.OrdinalIgnoreCase))).Select(a => (app: a, run: false)))
            .Concat((obs.Inputs ?? []).Where(i => i.Exe != null).Select(i => (app: new ObsAppAudio.App(i.Exe!, ObsAppAudio.NameOf(i.Exe!), "apps"), run: false)))
            .DistinctBy(x => x.app.Exe, StringComparer.OrdinalIgnoreCase);
        var o = new JsonObject
        {
            ["connected"] = obs.IsConnected,
            ["apps"] = new JsonArray(all.Select(x =>
            {
                var a = new JsonObject
                {
                    ["exe"] = x.app.Exe, ["name"] = x.app.Name, ["icon"] = x.app.Icon, ["running"] = x.run,
                    ["ready"] = ObsAppAudio.Ready.Any(r => r.Exe.Equals(x.app.Exe, StringComparison.OrdinalIgnoreCase)),
                };
                if (apps.SourceFor(x.app.Exe) is { } src) a["source"] = src;
                return (JsonNode)a;
            }).ToArray()),
            ["desktop"] = new JsonArray(apps.DesktopCaptures()
                .Select(n => (JsonNode)new JsonObject { ["name"] = n, ["muted"] = obs.Lookup(obs.InputMuted, n, async ct =>
                    (await obs.RequestAsync("GetInputMute", new JsonObject { ["inputName"] = n }, ct))!["inputMuted"]!.GetValue<bool>()) }).ToArray()),
        };
        if (apps.LastUndo is { } u)
            o["undo"] = new JsonObject { ["at"] = u.At.ToString("O"), ["sources"] = new JsonArray(u.Created.Select(n => (JsonNode)n).ToArray()) };
        return o;
    }

    public async Task<JsonObject?> ChangeAsync(JsonObject change, string? locale, ILayoutStore layout)
    {
        try
        {
            switch (change["action"]?.GetValue<string>())
            {
                case "create":
                    var list = (change["apps"] as JsonArray ?? []).Select(a => a?.GetValue<string>()).OfType<string>().ToList();
                    if (list.Count == 0) throw new EditException("edit.invalid", "Pick at least one program.");
                    if (list.Any(a => AppCapture.Normal(a) == null)) throw new EditException("edit.invalid", "That is not a program name (like Discord.exe).");
                    var created = await apps.CreateAsync(list, change["muteDesktop"]?.GetValue<bool>() ?? true, locale, CancellationToken.None);
                    return new JsonObject { ["created"] = new JsonArray(created.Select(n => (JsonNode)n).ToArray()) };
                case "undo":
                    if (!await apps.UndoAsync(CancellationToken.None)) throw new EditException("edit.nothing-to-undo", "Nothing to undo.");
                    return null;
                default: throw new EditException("edit.invalid", "change.action must be create or undo");
            }
        }
        catch (ActionException e) { throw new EditException("edit.unavailable", e.Message); }
    }
}
