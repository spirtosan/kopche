using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Platform;
using Kopche.Core.State;
using Microsoft.Extensions.DependencyInjection;

namespace Kopche.Plugins.Obs;

/// <summary>obs.* state keys. Everything is "unavailable" (grey keys) while OBS is not connected.</summary>
public sealed class ObsStateProvider : IStateProvider, IDisposable
{
    private static readonly HashSet<string> Plain = ["obs.scene", "obs.streaming", "obs.stream.time", "obs.recording", "obs.record.time", "obs.recording.paused", "obs.replay.active", "obs.virtualcam", "obs.studioMode", "obs.connected", "obs.stream.hears", "obs.camera.shown", "obs.camera.warning"];
    private static readonly HashSet<string> WithArg = ["obs.source.muted", "obs.app.muted", "obs.item.visible", "obs.filter.enabled", "obs.role", "obs.slot.live", "obs.scene.live", "obs.scene.warning", "obs.private", "obs.private.warning", "obs.private.long"];
    private readonly ObsClient _obs;
    private readonly ObsSlots _roles;
    private readonly ObsPrivate? _private;
    private readonly ObsSources? _sources;
    private readonly ObsCamera? _camera;
    private readonly Timer _ticker;

    public void Dispose() => _ticker.Dispose();

    /// <summary>"12:34" or "1:02:03"; null when not live (the key then looks like a normal key).</summary>
    private static string? Time(TimeSpan? t) => t is { } v ? (v.TotalHours >= 1 ? $"{(int)v.TotalHours}:{v.Minutes:00}:{v.Seconds:00}" : $"{v.Minutes}:{v.Seconds:00}") : null;

    public ObsStateProvider(ObsClient obs, ObsSlots roles, ObsPrivate? privateModes = null, ObsSources? sources = null, ObsCamera? camera = null)
    {
        _obs = obs;
        _camera = camera;
        if (camera != null) camera.Changed += () => Changed?.Invoke();
        _roles = roles;
        _private = privateModes;
        _sources = sources;
        if (privateModes != null) privateModes.Changed += () => Changed?.Invoke();
        if (sources != null) sources.Changed += () => Changed?.Invoke();
        var tick = 0;
        obs.Changed += () => Changed?.Invoke();
        roles.Changed += () => Changed?.Invoke(); // a slot got another scene
        obs.ScenesChanged += () => Changed?.Invoke(); // a scene key's scene may be gone or back
        // The live / recording time ticks: refresh twice a second while OBS streams or records.
        // A private mode's reminder pulse starts after some minutes: checked every 15 s while one is on.
        _ticker = new Timer(_ =>
        {
            if (_obs.IsConnected && (_obs.Streaming || _obs.Recording)) Changed?.Invoke();
            else if (++tick % 30 == 0 && _private?.AnyOn == true) Changed?.Invoke();
        }, null, 500, 500);
    }

    public string Root => "obs";
    public event Action? Changed;

    public string? Check(StateRef r)
    {
        if (Plain.Contains(r.Name)) return r.Arg == null ? null : $"'{r.Name}' takes no argument";
        if (WithArg.Contains(r.Name))
        {
            if (r.Arg == null) return $"'{r.Name}' needs an argument";
            if (r.Name is "obs.role" or "obs.slot.live" or "obs.scene.live" or "obs.scene.warning") return null; // any slot id / scene name
            if (r.Name is "obs.private" or "obs.private.warning")
                return r.Arg is ObsPrivate.Chat or ObsPrivate.Call or ObsPrivate.Talk or "hold" ? null : $"'{r.Name}' takes chat, call, talk or hold";
            if (r.Name == "obs.private.long")
                return r.Arg.Split('|') is [ObsPrivate.Chat or ObsPrivate.Call or ObsPrivate.Talk, var m] && int.TryParse(m, out _) ? null : $"'{r.Name}' takes 'chat|minutes', 'call|minutes' or 'talk|minutes'";
            if (r.Name == "obs.app.muted") return AppCapture.Normal(r.Arg) == null ? $"'{r.Name}' needs a program name like Discord.exe" : null;
            if (r.Name != "obs.source.muted" && !r.Arg.Contains('/')) return $"'{r.Name}' needs 'scene/item' or 'source/filter'";
            return null;
        }
        return $"unknown state key '{r.Name}'";
    }

    public object? Read(StateRef r)
    {
        if (r.Name == "obs.connected") return _obs.IsConnected;
        if (r.Name == "obs.camera.shown") return _camera?.Shown ?? (object)Unavailable.Value;
        if (r.Name == "obs.camera.warning") return _camera?.Warning;
        if (r.Name.StartsWith("obs.private", StringComparison.Ordinal) || r.Name == "obs.stream.hears") return ReadPrivate(r);
        if (r.Name == "obs.role") return _roles.Resolve(r.Arg!); // a setting, not OBS: never unavailable
        if (r.Name == "obs.slot.live") return _obs.IsConnected ? _roles.Resolve(r.Arg!) is { } sc && sc == _obs.Scene : Unavailable.Value;
        // M12b scene keys: live = that scene is on air (unavailable = OBS closed or OBS has no such scene: grey);
        // warning = "!" while OBS is connected and has no such scene (the key's badge), else nothing.
        if (r.Name == "obs.scene.warning") return _obs.IsConnected && !SceneExists(r.Arg!) ? "!" : null;
        if (r.Name == "obs.scene.live") return _obs.IsConnected && SceneExists(r.Arg!) ? _obs.Scene == r.Arg : Unavailable.Value;
        if (!_obs.IsConnected) return Unavailable.Value;
        switch (r.Name)
        {
            case "obs.scene": return _obs.Scene;
            case "obs.streaming": return _obs.Streaming;
            case "obs.stream.time": return Time(_obs.StreamTime);
            case "obs.record.time": return Time(_obs.RecordTime);
            case "obs.recording": return _obs.Recording;
            case "obs.recording.paused": return _obs.RecordingPaused;
            case "obs.replay.active": return _obs.ReplayActive ?? (object)Unavailable.Value;
            case "obs.virtualcam": return _obs.VirtualCam;
            case "obs.studioMode": return _obs.StudioMode;
            case "obs.app.muted":
                // M23: the program's own sound source in OBS; none → grey (unavailable) until it is made.
                if (_obs.Inputs?.FirstOrDefault(i => i.Exe != null && string.Equals(i.Exe, AppCapture.Normal(r.Arg), StringComparison.OrdinalIgnoreCase)) is not { } capture)
                    return Unavailable.Value;
                return _obs.Lookup(_obs.InputMuted, capture.Name, async ct =>
                    (await _obs.RequestAsync("GetInputMute", new JsonObject { ["inputName"] = capture.Name }, ct))!["inputMuted"]!.GetValue<bool>()) ?? (object)Unavailable.Value;
            case "obs.source.muted":
                return _obs.Lookup(_obs.InputMuted, r.Arg!, async ct =>
                    (await _obs.RequestAsync("GetInputMute", new JsonObject { ["inputName"] = r.Arg }, ct))!["inputMuted"]!.GetValue<bool>()) ?? (object)Unavailable.Value;
            case "obs.item.visible":
                var (scene, item) = Split(r.Arg!);
                return _obs.Lookup(_obs.ItemVisible, r.Arg!, async ct =>
                {
                    var id = await _obs.SceneItemIdAsync(scene, item, ct);
                    return (await _obs.RequestAsync("GetSceneItemEnabled", new JsonObject { ["sceneName"] = scene, ["sceneItemId"] = id }, ct))!["sceneItemEnabled"]!.GetValue<bool>();
                }) ?? (object)Unavailable.Value;
            case "obs.filter.enabled":
                var (source, filter) = Split(r.Arg!);
                return _obs.Lookup(_obs.FilterEnabled, r.Arg!, async ct =>
                    (await _obs.RequestAsync("GetSourceFilter", new JsonObject { ["sourceName"] = source, ["filterName"] = filter }, ct))!["filterEnabled"]!.GetValue<bool>()) ?? (object)Unavailable.Value;
            default: return Unavailable.Value;
        }
    }

    /// <summary>
    /// Private from stream. <c>obs.private(mode)</c>: the mode is on (hold: the key is held); grey while OBS is closed or a
    /// slot the mode needs is not chosen. <c>obs.private.warning(mode)</c>: "!" then (the key's badge).
    /// <c>obs.private.long('mode|minutes')</c>: on longer than that (the reminder pulse). <c>obs.stream.hears</c>: the
    /// tile's chips, e.g. "mic:0,sports_esports:1" (1 = on the stream, 0 = not).
    /// </summary>
    private object? ReadPrivate(StateRef r)
    {
        if (_private == null || _sources == null) return Unavailable.Value;
        switch (r.Name)
        {
            case "obs.private.warning":
                return _obs.IsConnected && _private.MissingSlot(r.Arg!) != null ? "!" : null;
            case "obs.private.long":
                var parts = r.Arg!.Split('|');
                return _private.OnLongerThan(parts[0], int.Parse(parts[1]));
            case "obs.stream.hears":
                if (!_obs.IsConnected) return Unavailable.Value;
                var chips = _private.StreamHears();
                return chips.Count == 0 ? null : string.Join(",", chips.Select(c => $"{c.icon}:{(c.on ? 1 : 0)}"));
            default: // obs.private
                if (!_obs.IsConnected || _private.MissingSlot(r.Arg!) != null) return Unavailable.Value;
                return r.Arg == "hold" ? _private.Holding : _private.IsOn(r.Arg!);
        }
    }

    /// <summary>While the scene list is not known yet, every scene counts as there.</summary>
    private bool SceneExists(string name) => _obs.Scenes is not { Count: > 0 } all || all.Any(s => s.Name == name);

    /// <summary>"scene/item": split at the last '/' so scene names may contain one.</summary>
    internal static (string, string) Split(string arg)
    {
        var i = arg.LastIndexOf('/');
        return i <= 0 ? (arg, "") : (arg[..i], arg[(i + 1)..]);
    }
}

/// <summary>Base for obs.* actions: waits for OBS to confirm by event so the new look reaches the deck before "done".</summary>
public abstract class ObsAction(ObsClient obs, string id) : IActionPlugin
{
    protected ObsClient Obs { get; } = obs;
    public PluginInfo Info { get; } = new(id, "obs", DefaultTimeoutMs: 10000);
    public abstract Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct);

    protected Task ConfirmAsync(Func<bool> cond, CancellationToken ct) => Obs.WaitForAsync(cond, TimeSpan.FromSeconds(3), ct);

    /// <summary>"start" / "stop" / "toggle" (default toggle) → the wanted end state.</summary>
    protected static bool Target(JsonObject step, bool current, string param = "action") =>
        (Param.OptString(step, param) ?? "toggle") switch
        {
            "start" or "true" => true,
            "stop" or "false" => false,
            "toggle" => !current,
            var other => throw Param.Invalid(param, $"'{other}' must be start, stop or toggle"),
        };
}

/// <summary>
/// obs.scene: <c>scene</c> (a name) or <c>role</c> (a scene slot id, chosen in the editors' "OBS scenes" section).
/// A role nobody chose is skipped, unless <c>required: true</c>.
/// </summary>
public sealed class ObsScenePlugin(ObsClient obs, ObsSlots roles) : ObsAction(obs, "obs.scene")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        string scene;
        if (Param.OptString(step, "role") is { } role)
        {
            if (roles.Resolve(role) is not { } chosen)
                return Param.Bool(step, "required", false)
                    ? StepResult.Fail("obs.role-not-set", $"no scene chosen for '{roles.Get(role)?.NameIn(null) ?? role}' (Edit keys → OBS scenes)")
                    : new StepResult(true, Message: $"skipped: no scene chosen for '{role}'");
            scene = chosen;
        }
        else scene = Param.String(step, "scene");
        await Obs.RequestAsync("SetCurrentProgramScene", new JsonObject { ["sceneName"] = scene }, ct);
        await ConfirmAsync(() => Obs.Scene == scene, ct);
        return StepResult.Success;
    }
}

public sealed class ObsStreamPlugin(ObsClient obs) : ObsAction(obs, "obs.stream")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var on = Target(step, Obs.Streaming);
        if (on == Obs.Streaming) return StepResult.Success;
        await Obs.RequestAsync(on ? "StartStream" : "StopStream", null, ct);
        await ConfirmAsync(() => Obs.Streaming == on, ct);
        return StepResult.Success;
    }
}

public sealed class ObsRecordPlugin(ObsClient obs) : ObsAction(obs, "obs.record")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var action = Param.OptString(step, "action") ?? "toggle";
        switch (action)
        {
            case "pause":
                if (!Obs.Recording || Obs.RecordingPaused) return StepResult.Success;
                await Obs.RequestAsync("PauseRecord", null, ct);
                await ConfirmAsync(() => Obs.RecordingPaused, ct);
                return StepResult.Success;
            case "resume":
                if (!Obs.RecordingPaused) return StepResult.Success;
                await Obs.RequestAsync("ResumeRecord", null, ct);
                await ConfirmAsync(() => !Obs.RecordingPaused, ct);
                return StepResult.Success;
        }
        var on = Target(step, Obs.Recording);
        if (on == Obs.Recording) return StepResult.Success;
        await Obs.RequestAsync(on ? "StartRecord" : "StopRecord", null, ct);
        await ConfirmAsync(() => Obs.Recording == on, ct);
        return StepResult.Success;
    }
}

public sealed class ObsReplaySavePlugin(ObsClient obs) : ObsAction(obs, "obs.replay.save")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        if (Obs.IsConnected && Obs.ReplayActive != true)
            throw new ActionException("obs.not-configured", "The replay buffer is not running in OBS");
        await Obs.RequestAsync("SaveReplayBuffer", null, ct);
        return StepResult.Success;
    }
}

public sealed class ObsVirtualCamPlugin(ObsClient obs) : ObsAction(obs, "obs.virtualcam")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var on = Target(step, Obs.VirtualCam);
        if (on == Obs.VirtualCam) return StepResult.Success;
        await Obs.RequestAsync(on ? "StartVirtualCam" : "StopVirtualCam", null, ct);
        await ConfirmAsync(() => Obs.VirtualCam == on, ct);
        return StepResult.Success;
    }
}

public sealed class ObsSourceMutePlugin(ObsClient obs) : ObsAction(obs, "obs.source.mute")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var source = Param.String(step, "source");
        var value = Param.Toggle(step, "value", out var toggle);
        if (toggle)
            value = !(await Obs.RequestAsync("GetInputMute", new JsonObject { ["inputName"] = source }, ct))!["inputMuted"]!.GetValue<bool>();
        await Obs.RequestAsync("SetInputMute", new JsonObject { ["inputName"] = source, ["inputMuted"] = value }, ct);
        await ConfirmAsync(() => Obs.InputMuted.TryGetValue(source, out var m) && m == value, ct);
        return StepResult.Success;
    }
}

public sealed class ObsItemVisiblePlugin(ObsClient obs) : ObsAction(obs, "obs.item.visible")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var scene = Param.String(step, "scene");
        var item = Param.String(step, "item");
        var id = await Obs.SceneItemIdAsync(scene, item, ct);
        var value = Param.Toggle(step, "value", out var toggle);
        if (toggle)
            value = !(await Obs.RequestAsync("GetSceneItemEnabled", new JsonObject { ["sceneName"] = scene, ["sceneItemId"] = id }, ct))!["sceneItemEnabled"]!.GetValue<bool>();
        await Obs.RequestAsync("SetSceneItemEnabled", new JsonObject { ["sceneName"] = scene, ["sceneItemId"] = id, ["sceneItemEnabled"] = value }, ct);
        await ConfirmAsync(() => Obs.ItemVisible.TryGetValue($"{scene}/{item}", out var v) && v == value, ct);
        return StepResult.Success;
    }
}

public sealed class ObsFilterPlugin(ObsClient obs) : ObsAction(obs, "obs.filter")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var source = Param.String(step, "source");
        var filter = Param.String(step, "filter");
        var value = Param.Toggle(step, "value", out var toggle);
        if (toggle)
            value = !(await Obs.RequestAsync("GetSourceFilter", new JsonObject { ["sourceName"] = source, ["filterName"] = filter }, ct))!["filterEnabled"]!.GetValue<bool>();
        await Obs.RequestAsync("SetSourceFilterEnabled", new JsonObject { ["sourceName"] = source, ["filterName"] = filter, ["filterEnabled"] = value }, ct);
        await ConfirmAsync(() => Obs.FilterEnabled.TryGetValue($"{source}/{filter}", out var v) && v == value, ct);
        return StepResult.Success;
    }
}

public sealed class ObsTextPlugin(ObsClient obs) : ObsAction(obs, "obs.text")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        await Obs.RequestAsync("SetInputSettings", new JsonObject
        {
            ["inputName"] = Param.String(step, "source"),
            ["inputSettings"] = new JsonObject { ["text"] = Param.OptString(step, "text") ?? "" },
        }, ct);
        return StepResult.Success;
    }
}

public sealed class ObsStudioPlugin(ObsClient obs) : ObsAction(obs, "obs.studio")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var value = Param.Toggle(step, "value", out var toggle);
        var on = toggle ? !Obs.StudioMode : value!.Value;
        await Obs.RequestAsync("SetStudioModeEnabled", new JsonObject { ["studioModeEnabled"] = on }, ct);
        await ConfirmAsync(() => Obs.StudioMode == on, ct);
        return StepResult.Success;
    }
}

/// <summary>obs.transition — in studio mode: send preview to program (optionally with a named transition).</summary>
public sealed class ObsTransitionPlugin(ObsClient obs) : ObsAction(obs, "obs.transition")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        if (Param.OptString(step, "transition") is { } name)
            await Obs.RequestAsync("SetCurrentSceneTransition", new JsonObject { ["transitionName"] = name }, ct);
        await Obs.RequestAsync("TriggerStudioModeTransition", null, ct);
        return StepResult.Success;
    }
}

/// <summary>Lets the deck server report "OBS connected / not running" in the snapshot.</summary>
public sealed class ObsAgentStatus(ObsClient obs) : Kopche.Core.State.IAgentStatusPart
{
    public string Name => "obs";
    public string Value => obs.Status;
    public event Action? Changed { add => obs.Changed += value; remove => obs.Changed -= value; }
}

public static class ObsPlugins
{
    public static IServiceCollection AddObsPlugins(this IServiceCollection s)
    {
        s.AddSingleton<ObsClient>();
        s.AddSingleton<ObsSlots>();
        s.AddSingleton<Kopche.Core.Backup.IReloadAfterRestore>(sp => sp.GetRequiredService<ObsSlots>());
        s.AddSingleton<IStateProvider, ObsStateProvider>();
        s.AddSingleton<ObsSceneKeys>();
        s.AddSingleton<Kopche.Core.Layout.IKeyGenerator>(sp => sp.GetRequiredService<ObsSceneKeys>());
        s.AddHostedService<ObsSceneKeyKeeper>();
        s.AddSingleton<Kopche.Core.State.IAgentStatusPart, ObsAgentStatus>();
        s.AddSingleton<IActionPlugin, ObsScenePlugin>();
        s.AddSingleton<IActionPlugin, ObsGoLivePlugin>();
        s.AddSingleton<IActionPlugin, ObsBrbPlugin>();
        s.AddSingleton<IActionPlugin, ObsSlotPlugin>();
        s.AddSingleton<IActionPlugin, ObsStreamPlugin>();
        s.AddSingleton<IActionPlugin, ObsRecordPlugin>();
        s.AddSingleton<IActionPlugin, ObsReplaySavePlugin>();
        s.AddSingleton<IActionPlugin, ObsVirtualCamPlugin>();
        s.AddSingleton<IActionPlugin, ObsSourceMutePlugin>();
        // M23: "Mute on stream" per program + "Create OBS audio sources for me"
        s.AddSingleton<ObsAppAudio>();
        s.AddSingleton<IActionPlugin, ObsAppMutePlugin>();
        s.AddSingleton<IOptionsSource, ObsAppsOptions>();
        s.AddSingleton<Kopche.Core.Editor.IEditorSection, ObsAppAudioSection>();
        s.AddSingleton<IActionPlugin, ObsItemVisiblePlugin>();
        s.AddSingleton<IActionPlugin, ObsFilterPlugin>();
        s.AddSingleton<IActionPlugin, ObsTextPlugin>();
        s.AddSingleton<IActionPlugin, ObsStudioPlugin>();
        s.AddSingleton<IActionPlugin, ObsTransitionPlugin>();
        s.AddSingleton<IActionPlugin, ObsStreamHearsPlugin>();
        // Private from stream (M16)
        HoldActions.Register("obs.private.hold");
        s.AddSingleton<ObsSources>();
        s.AddSingleton<Kopche.Core.Backup.IReloadAfterRestore>(sp => sp.GetRequiredService<ObsSources>());
        s.AddSingleton<ObsPrivate>();
        s.AddSingleton<IActionPlugin, ObsPrivateChatPlugin>();
        s.AddSingleton<IActionPlugin, ObsPrivateCallPlugin>();
        s.AddSingleton<IActionPlugin, ObsPrivateHoldPlugin>();
        s.AddSingleton<IActionPlugin, ObsPrivateTalkPlugin>();
        // M30 stream keys
        s.AddSingleton<ObsCamera>();
        s.AddSingleton<IActionPlugin, ObsCameraPlugin>();
        s.AddSingleton<Kopche.Core.Editor.IEditorSection, ObsSourcesSection>();
        s.AddSingleton<IOptionsSource, ObsScenesOptions>();
        s.AddSingleton<IOptionsSource, ObsInputsOptions>();
        s.AddSingleton<IOptionsSource>(sp => new ObsSlotsOptions(sp.GetRequiredService<ObsSlots>()));
        s.AddSingleton<IOptionsSource>(sp => new ObsSlotsOptions(sp.GetRequiredService<ObsSlots>(), "obs.slots.stay", "stay",
            ("Stay on the scene that is on", "Останете на текущата сцена", "Остаться на текущей сцене")));
        s.AddSingleton<IOptionsSource>(sp => new ObsSlotsOptions(sp.GetRequiredService<ObsSlots>(), "obs.slots.stop", "now",
            ("Nothing — stop right away", "Нищо — спрете веднага", "Ничего — остановить сразу")));
        s.AddSingleton<IOptionsSource>(sp => new ObsSlotsOptions(sp.GetRequiredService<ObsSlots>(), "obs.slots.back", "back",
            ("Where I was", "Където бях", "Где я был")));
        s.AddSingleton<Kopche.Core.Editor.IEditorSection, ObsScenesSection>();
        return s;
    }
}

/// <summary><c>obs.scenes</c>: OBS's scenes in its own order (the last known list while OBS is closed).</summary>
public sealed class ObsScenesOptions(ObsClient obs) : IOptionsSource
{
    public string Id => "obs.scenes";

    public Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<OptionItem>>((obs.Scenes ?? []).Select(s => new OptionItem(s.Name)).ToList());
}

/// <summary><c>obs.inputs</c>: OBS sources (mic, desktop audio, text…); empty while OBS is closed.</summary>
public sealed class ObsInputsOptions(ObsClient obs) : IOptionsSource
{
    public string Id => "obs.inputs";

    public async Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct)
    {
        if (!obs.IsConnected) return [];
        try
        {
            var list = (await obs.RequestAsync("GetInputList", null, ct))?["inputs"] as JsonArray ?? [];
            return list.OfType<JsonObject>().Select(i => i["inputName"]?.GetValue<string>()).OfType<string>()
                .Order(StringComparer.CurrentCultureIgnoreCase).Select(n => new OptionItem(n)).ToList();
        }
        catch (ActionException) { return []; }
    }
}

