using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Config;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;

namespace Kopche.Plugins.Obs;

/// <summary>
/// "Private from stream": modes that hide things from the stream in OBS only (Windows audio is not touched, so you
/// still hear Discord and your friends still hear you). A mode remembers exactly what it changed, so the second press
/// puts back only that. Kept in <c>private-modes.json</c> (this PC only, not in backups) so a restart of Kopche
/// does not forget it. A mode ends by itself when OBS shows that everything it changed was put back by hand.
/// </summary>
public sealed class ObsPrivate
{
    public const string Chat = "chat", Call = "call", Talk = "talk";

    /// <summary>What one mode changed: sources it muted, items it showed / hid, the scene it left, the Windows app group
    /// it muted (Talk; null = none).</summary>
    public sealed record Record(DateTimeOffset Since, List<string> Muted, List<ItemChange> Items, string? SceneBefore, string? SceneSet, string? Group = null);

    /// <summary>A scene item the mode switched (<c>Shown</c> = the mode made it visible, false = it hid it).</summary>
    public sealed record ItemChange(string Scene, int Id, string Source, bool Shown);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly ObsClient _obs;
    private readonly ObsSources _sources;
    private readonly ObsSlots _slots;
    private readonly TimeProvider _time;
    private readonly ILogger _log;
    private readonly IAudioGroups? _groups;
    private readonly IGamePushToTalk? _ptt;
    private readonly string _file;
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _busy = new(1, 1);
    private readonly SemaphoreSlim _holdGate = new(1, 1); // down and up of a hold key run one after the other
    private Dictionary<string, Record> _modes;
    private readonly HashSet<string> _held = []; // hold-to-mute: sources muted by a held key, by key id + source

    public event Action? Changed;

    public ObsPrivate(ObsClient obs, ObsSources sources, ObsSlots slots, AgentOptions options, ILogger<ObsPrivate> log, TimeProvider? time = null, IAudioGroups? groups = null, IGamePushToTalk? ptt = null)
    {
        _groups = groups;
        _ptt = ptt;
        _obs = obs;
        _sources = sources;
        _slots = slots;
        _time = time ?? TimeProvider.System;
        _log = log;
        _file = Path.Combine(options.ConfigDir, "private-modes.json");
        _modes = Load();
        ptt?.SetPaused(Talk, IsOn(Talk)); // M32: Talk lets go of the game's push-to-talk key (also when on from the last run)
        obs.Changed += CheckEndedByHand;
        if (groups != null) groups.Changed += CheckEndedByHand;
    }

    public Record? Get(string mode) { lock (_gate) return _modes.GetValueOrDefault(mode); }
    public bool IsOn(string mode) => Get(mode) != null;
    public bool AnyOn { get { lock (_gate) return _modes.Count > 0; } }

    /// <summary>On longer than <paramref name="minutes"/> (0 = never): the key pulses as a reminder.</summary>
    public bool OnLongerThan(string mode, int minutes) =>
        minutes > 0 && Get(mode) is { } r && _time.GetUtcNow() - r.Since >= TimeSpan.FromMinutes(minutes);

    /// <summary>Source slots a mode needs, so its key can go grey with a reason when one is not chosen or gone.</summary>
    public static IReadOnlyList<string> Needs(string mode, JsonObject? step = null) => mode switch
    {
        Chat => ["mic"],
        Call => ["mic"],
        Talk => ["mic"],
        "hold" => ["mic"],
        _ => [],
    };

    /// <summary>The first slot a mode needs that is not chosen or not in OBS; null = ready.</summary>
    public string? MissingSlot(string mode) => Needs(mode).FirstOrDefault(s => _sources.Get(s).Source == null || !_sources.Found(s));

    public void NeedReady(string mode, string? locale)
    {
        if (!_obs.IsConnected) throw new ActionException("obs.not-running", "OBS is not running (or its WebSocket server is off)");
        if (MissingSlot(mode) is { } slot)
        {
            var name = ObsSources.Find(slot) is { } info ? Lang.Pick(locale, info.Name) : slot;
            throw new ActionException("obs.source-not-set", $"choose the OBS source for '{name}' (Edit keys → OBS sources)");
        }
    }

    // ---------- Private chat ----------

    /// <summary>
    /// Private chat on: mutes the mic (and Discord, when <paramref name="discord"/>) in OBS, shows the private overlay in
    /// the live scene (when <paramref name="overlay"/>). Off: puts back exactly what was changed.
    /// </summary>
    public async Task ToggleChatAsync(bool discord, bool overlay, string? locale, CancellationToken ct)
    {
        await _busy.WaitAsync(ct);
        try
        {
            if (Get(Chat) is { } rec) { await UndoAsync(Chat, rec, ct); return; }
            NeedReady(Chat, locale);
            var muted = new List<string>();
            var items = new List<ItemChange>();
            try
            {
                await MuteAsync("mic", muted, ct);
                if (discord) await MuteAsync("discord", muted, ct);
                if (overlay && _sources.Resolve("overlay") is { } ov && _obs.Scene is { } scene)
                    await SwitchItemsAsync(scene, ov, show: true, items, ct);
            }
            catch
            {
                await UndoAsync(Chat, new Record(_time.GetUtcNow(), muted, items, null, null), ct, save: false);
                throw;
            }
            Save(Chat, new Record(_time.GetUtcNow(), muted, items, null, null));
        }
        finally { _busy.Release(); }
    }

    // ---------- Work call ----------

    /// <summary>
    /// Work call on: mutes the mic in OBS, switches to the BRB scene slot (when <paramref name="brb"/>), hides the camera
    /// in every scene that shows it (when <paramref name="camera"/>). Off: back to the scene you were on, the rest put back.
    /// </summary>
    public async Task ToggleCallAsync(bool brb, bool camera, string? locale, CancellationToken ct)
    {
        await _busy.WaitAsync(ct);
        try
        {
            if (Get(Call) is { } rec) { await UndoAsync(Call, rec, ct); return; }
            NeedReady(Call, locale);
            string? brbScene = null;
            if (brb)
            {
                brbScene = _slots.Resolve("brb");
                if (brbScene == null)
                    throw new ActionException("obs.role-not-set", $"no scene chosen for '{_slots.Get("brb")?.NameIn(locale) ?? "BRB"}' (Edit keys → OBS scenes)");
            }
            var muted = new List<string>();
            var items = new List<ItemChange>();
            var before = _obs.Scene;
            string? set = null;
            try
            {
                await MuteAsync("mic", muted, ct);
                if (camera && _sources.Resolve("camera") is { } cam)
                    foreach (var scene in (_obs.Scenes ?? []).Select(s => s.Name).DefaultIfEmpty(_obs.Scene).OfType<string>().Distinct())
                        await SwitchItemsAsync(scene, cam, show: false, items, ct);
                if (brbScene != null && _obs.Scene != brbScene)
                {
                    await _obs.RequestAsync("SetCurrentProgramScene", new JsonObject { ["sceneName"] = brbScene }, ct);
                    await _obs.WaitForAsync(() => _obs.Scene == brbScene, TimeSpan.FromSeconds(3), ct);
                    set = brbScene;
                }
            }
            catch
            {
                await UndoAsync(Call, new Record(_time.GetUtcNow(), muted, items, before, set), ct, save: false);
                throw;
            }
            Save(Call, new Record(_time.GetUtcNow(), muted, items, set != null ? before : null, set));
        }
        finally { _busy.Release(); }
    }

    // ---------- Talk ----------

    /// <summary>
    /// Talk on (M30): the stream stops hearing your mic (OBS) and the app group (<paramref name="group"/>, e.g. games)
    /// is muted in Windows — for you and for the stream, whose game sound comes from those programs. Sticky: a game
    /// that starts later is muted too. "Game push-to-talk" (M32) lets go meanwhile, so the party stops hearing you.
    /// Off: puts back exactly what was changed.
    /// </summary>
    public async Task ToggleTalkAsync(string group, string? locale, CancellationToken ct)
    {
        await _busy.WaitAsync(ct);
        try
        {
            if (Get(Talk) is { } rec) { await UndoAsync(Talk, rec, ct); return; }
            NeedReady(Talk, locale);
            if (_groups == null || _groups.IsMuted(group) == null)
                throw new ActionException("audio.group-not-found", $"no app group '{group}' (audio-groups.json)");
            var muted = new List<string>();
            string? groupMuted = null;
            try
            {
                await MuteAsync("mic", muted, ct);
                if (_groups.IsMuted(group) != true)
                {
                    _groups.SetGroupMute(group, true, sticky: true);
                    groupMuted = group;
                }
            }
            catch
            {
                await UndoAsync(Talk, new Record(_time.GetUtcNow(), muted, [], null, null, groupMuted), ct, save: false);
                throw;
            }
            Save(Talk, new Record(_time.GetUtcNow(), muted, [], null, null, groupMuted));
        }
        finally { _busy.Release(); }
    }

    // ---------- Hold to mute ----------

    /// <summary>Hold to mute (cough key): down mutes the mic in OBS (if it was on), up puts it back (only if this key muted it).</summary>
    public async Task HoldAsync(string keyId, bool down, string? locale, CancellationToken ct)
    {
        var tag = keyId + "\n";
        await _holdGate.WaitAsync(ct);
        try { await HoldStepAsync(tag, down, locale, ct); }
        finally { _holdGate.Release(); }
        Changed?.Invoke();
    }

    private async Task HoldStepAsync(string tag, bool down, string? locale, CancellationToken ct)
    {
        if (down)
        {
            NeedReady("hold", locale);
            var muted = new List<string>();
            await MuteAsync("mic", muted, ct);
            lock (_gate) foreach (var m in muted) _held.Add(tag + m);
        }
        else
        {
            List<string> mine;
            lock (_gate) { mine = _held.Where(h => h.StartsWith(tag, StringComparison.Ordinal)).ToList(); foreach (var h in mine) _held.Remove(h); }
            foreach (var source in mine.Select(h => h[tag.Length..]))
                await SetMuteAsync(source, false, ct);
        }
    }

    public bool Holding { get { lock (_gate) return _held.Count > 0; } }

    // ---------- helpers ----------

    /// <summary>Mutes a slot's source in OBS if it is not muted already; notes it in <paramref name="muted"/>.</summary>
    private async Task MuteAsync(string slot, List<string> muted, CancellationToken ct)
    {
        if (_sources.Resolve(slot) is not { } source) return;
        var now = (await _obs.RequestAsync("GetInputMute", new JsonObject { ["inputName"] = source }, ct))!["inputMuted"]!.GetValue<bool>();
        if (now) return;
        await SetMuteAsync(source, true, ct);
        muted.Add(source);
    }

    private async Task SetMuteAsync(string source, bool mute, CancellationToken ct)
    {
        await _obs.RequestAsync("SetInputMute", new JsonObject { ["inputName"] = source, ["inputMuted"] = mute }, ct);
        await _obs.WaitForAsync(() => _obs.InputMuted.TryGetValue(source, out var m) && m == mute, TimeSpan.FromSeconds(3), ct);
    }

    /// <summary>Shows / hides every item of <paramref name="scene"/> that shows <paramref name="source"/> and is not that way already.</summary>
    private async Task SwitchItemsAsync(string scene, string source, bool show, List<ItemChange> changed, CancellationToken ct)
    {
        foreach (var item in await _obs.SceneItemsAsync(scene, ct))
        {
            if (item.Source != source || item.Enabled == show) continue;
            await _obs.RequestAsync("SetSceneItemEnabled", new JsonObject { ["sceneName"] = scene, ["sceneItemId"] = item.Id, ["sceneItemEnabled"] = show }, ct);
            changed.Add(new ItemChange(scene, item.Id, source, show));
        }
    }

    /// <summary>Puts back what a mode changed — only what is still the way the mode left it.</summary>
    private async Task UndoAsync(string mode, Record rec, CancellationToken ct, bool save = true)
    {
        if (!_obs.IsConnected && rec.Muted.Count == 0 && rec.Items.Count == 0 && rec.SceneSet == null && rec.Group != null)
        {
            // Only Windows was changed (the mic was muted already): OBS is not needed to put it back.
            if (_groups?.IsMuted(rec.Group) == true) _groups.SetGroupMute(rec.Group, false, sticky: false);
            if (save) Save(mode, null);
            return;
        }
        if (!_obs.IsConnected) throw new ActionException("obs.not-running", "OBS is not running (or its WebSocket server is off)");
        if (rec.SceneSet != null && rec.SceneBefore != null && _obs.Scene == rec.SceneSet &&
            (_obs.Scenes is not { Count: > 0 } all || all.Any(s => s.Name == rec.SceneBefore)))
        {
            await _obs.RequestAsync("SetCurrentProgramScene", new JsonObject { ["sceneName"] = rec.SceneBefore }, ct);
            await _obs.WaitForAsync(() => _obs.Scene == rec.SceneBefore, TimeSpan.FromSeconds(3), ct);
        }
        foreach (var item in rec.Items)
        {
            try
            {
                var now = await _obs.SceneItemsAsync(item.Scene, ct);
                if (now.FirstOrDefault(i => i.Id == item.Id && i.Source == item.Source) is { } still && still.Enabled == item.Shown)
                    await _obs.RequestAsync("SetSceneItemEnabled", new JsonObject { ["sceneName"] = item.Scene, ["sceneItemId"] = item.Id, ["sceneItemEnabled"] = !item.Shown }, ct);
            }
            catch (ActionException e) { _log.LogInformation("Private {Mode}: item {Scene}/{Source} not put back: {Msg}", mode, item.Scene, item.Source, e.Message); }
        }
        foreach (var source in rec.Muted)
        {
            try { await SetMuteAsync(source, false, ct); }
            catch (ActionException e) { _log.LogInformation("Private {Mode}: {Source} not unmuted: {Msg}", mode, source, e.Message); }
        }
        if (rec.Group != null && _groups?.IsMuted(rec.Group) == true)
            _groups.SetGroupMute(rec.Group, false, sticky: false);
        if (save) Save(mode, null);
    }

    /// <summary>Everything the mode changed was put back in OBS by hand: the mode is over (the key goes off by itself).</summary>
    private void CheckEndedByHand()
    {
        if (!_obs.IsConnected || _busy.CurrentCount == 0) return;
        List<(string mode, Record rec)> modes;
        lock (_gate) modes = _modes.Select(m => (m.Key, m.Value)).ToList();
        foreach (var (mode, rec) in modes)
        {
            if (rec.Muted.Count == 0 && rec.Items.Count == 0 && rec.SceneSet == null && rec.Group == null) continue; // nothing to watch
            var mutesBack = rec.Muted.All(s => _obs.InputMuted.TryGetValue(s, out var m) && !m)
                && (rec.Group == null || _groups?.IsMuted(rec.Group) == false);
            var sceneBack = rec.SceneSet == null || (_obs.Scene != null && _obs.Scene != rec.SceneSet);
            var itemsBack = rec.Items.Count == 0 || (_obs.ProgramItems is { } live &&
                rec.Items.Where(i => i.Scene == _obs.Scene).All(i => live.FirstOrDefault(l => l.Id == i.Id) is not { } l || l.Enabled != i.Shown)
                && rec.Items.Any(i => i.Scene == _obs.Scene));
            if (mutesBack && sceneBack && itemsBack)
            {
                _log.LogInformation("Private {Mode}: everything was put back in OBS by hand; the mode is off", mode);
                Save(mode, null);
            }
        }
    }

    private void Save(string mode, Record? rec)
    {
        Dictionary<string, Record> copy;
        lock (_gate)
        {
            if (rec == null) _modes.Remove(mode); else _modes[mode] = rec;
            copy = new(_modes);
        }
        try
        {
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(copy, Json));
            File.Move(tmp, _file, overwrite: true);
        }
        catch (Exception e) { _log.LogWarning("Could not save private-modes.json: {Msg}", e.Message); }
        if (mode == Talk) _ptt?.SetPaused(Talk, rec != null);
        Changed?.Invoke();
    }

    private Dictionary<string, Record> Load()
    {
        try
        {
            if (File.Exists(_file))
                return JsonSerializer.Deserialize<Dictionary<string, Record>>(File.ReadAllText(_file), Json) ?? [];
        }
        catch (Exception e) { _log.LogWarning("private-modes.json unreadable, starting with no private mode: {Msg}", e.Message); }
        return [];
    }

    // ---------- what the stream hears / sees ----------

    /// <summary>
    /// For the "What the stream hears" tile: per chosen slot (mic, game, Discord, camera), is it on the stream now?
    /// Read from OBS only: audio = not muted and either a global audio source or a visible item of the live scene;
    /// camera = a visible item of the live scene. Unknown (still loading) slots are left out.
    /// </summary>
    public IReadOnlyList<(string slot, string icon, bool on)> StreamHears()
    {
        var list = new List<(string, string, bool)>();
        if (!_obs.IsConnected) return list;
        var live = _obs.ProgramItems;
        foreach (var slot in new[] { "mic", "game", "discord", "camera" })
        {
            if (_sources.Resolve(slot) is not { } source || !_sources.Found(slot)) continue;
            var info = ObsSources.Find(slot)!;
            var inScene = live?.Any(i => i.Source == source && i.Enabled);
            bool? on;
            if (info.Audio)
            {
                var muted = _obs.Lookup(_obs.InputMuted, source, async ct =>
                    (await _obs.RequestAsync("GetInputMute", new JsonObject { ["inputName"] = source }, ct))!["inputMuted"]!.GetValue<bool>());
                on = muted is not { } m ? null : !m && (_obs.GlobalAudio.Contains(source) || inScene == true);
                if (muted == false && !_obs.GlobalAudio.Contains(source) && inScene == null) on = null;
            }
            else on = inScene;
            if (on is { } v) list.Add((slot, info.Icon, v));
        }
        return list;
    }
}

/// <summary>obs.private.chat — Private chat on / off (mic + Discord muted in OBS, private overlay shown).</summary>
public sealed class ObsPrivateChatPlugin(ObsClient obs, ObsPrivate modes) : ObsAction(obs, "obs.private.chat")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        await modes.ToggleChatAsync(Param.Bool(step, "discord", true), Param.Bool(step, "overlay", true), ctx.Locale, ct);
        return StepResult.Success;
    }
}

/// <summary>obs.private.call — Work call on / off (mic muted in OBS, BRB scene, camera hidden).</summary>
public sealed class ObsPrivateCallPlugin(ObsClient obs, ObsPrivate modes) : ObsAction(obs, "obs.private.call")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        await modes.ToggleCallAsync(Param.Bool(step, "brb", true), Param.Bool(step, "camera", true), ctx.Locale, ct);
        return StepResult.Success;
    }
}

/// <summary>obs.private.talk — Talk on / off (mic muted in OBS, an app group muted in Windows: games by default).</summary>
public sealed class ObsPrivateTalkPlugin(ObsClient obs, ObsPrivate modes) : ObsAction(obs, "obs.private.talk")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        await modes.ToggleTalkAsync(Param.OptString(step, "group") ?? "games", ctx.Locale, ct);
        return StepResult.Success;
    }
}

/// <summary>obs.private.hold — Hold to mute: the mic is muted in OBS while the key is held (press down / up).</summary>
public sealed class ObsPrivateHoldPlugin : ObsAction, IHoldAction
{
    private readonly ObsPrivate _modes;

    public ObsPrivateHoldPlugin(ObsClient obs, ObsPrivate modes) : base(obs, "obs.private.hold")
    {
        _modes = modes;
        HoldActions.Register("obs.private.hold");
    }

    /// <summary>A plain tap (a deck too old to send down / up) changes nothing.</summary>
    public override Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct) =>
        Task.FromResult(new StepResult(true, Message: "hold the key to mute (a tap does nothing)"));

    public async Task<StepResult> HoldAsync(StepContext ctx, JsonObject step, bool down, CancellationToken ct)
    {
        await _modes.HoldAsync(ctx.KeyId, down, ctx.Locale, ct);
        return StepResult.Success;
    }
}

/// <summary>obs.stream.hears — the "What the stream hears" tile: it only shows (dynamic chips); a tap does nothing.</summary>
public sealed class ObsStreamHearsPlugin(ObsClient obs) : ObsAction(obs, "obs.stream.hears")
{
    public override Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct) => Task.FromResult(StepResult.Success);
}
