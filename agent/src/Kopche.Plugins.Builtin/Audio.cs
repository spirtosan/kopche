using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Platform;
using Kopche.Core.State;

namespace Kopche.Plugins.Builtin;

/// <summary>audio.* state keys, read live from Core Audio (docs/plugins.md §3 Audio).</summary>
public sealed class AudioStateProvider : IStateProvider
{
    private static readonly HashSet<string> Plain = ["audio.mic.muted", "audio.speakers.muted", "audio.volume.mic", "audio.volume.speakers", "audio.default.output", "audio.default.input"];
    private static readonly HashSet<string> WithArg = ["audio.device.muted", "audio.device.volume", "audio.app.muted", "audio.app.volume", "audio.group.muted", "audio.group.exceptMuted"];

    private readonly IAudioService _audio;
    private readonly AudioGroups _groups;

    public AudioStateProvider(IAudioService audio, AudioGroups groups)
    {
        _audio = audio;
        _groups = groups;
        audio.Changed += () => Changed?.Invoke();
        groups.Changed += () => Changed?.Invoke();
    }

    public string Root => "audio";
    public event Action? Changed;

    public string? Check(StateRef r)
    {
        if (Plain.Contains(r.Name)) return r.Arg == null ? null : $"'{r.Name}' takes no argument";
        if (WithArg.Contains(r.Name)) return r.Arg != null ? null : $"'{r.Name}' needs an argument, e.g. {r.Name}('name')";
        return $"unknown state key '{r.Name}'";
    }

    public object? Read(StateRef r)
    {
        switch (r.Name)
        {
            case "audio.mic.muted": return Muted("mic");
            case "audio.speakers.muted": return Muted("speakers");
            case "audio.device.muted": return Muted(r.Arg!);
            case "audio.volume.mic": return Volume("mic");
            case "audio.volume.speakers": return Volume("speakers");
            case "audio.device.volume": return Volume(r.Arg!);
            case "audio.default.output": return _audio.DefaultName(AudioFlow.Output) ?? (object)Unavailable.Value;
            case "audio.default.input": return _audio.DefaultName(AudioFlow.Input) ?? (object)Unavailable.Value;
            case "audio.app.muted": return App(r.Arg!) is { } a ? a.Muted : Unavailable.Value;
            case "audio.app.volume": return App(r.Arg!) is { } b ? (double)b.Volume : Unavailable.Value;
            case "audio.group.muted": return _groups.IsMuted(r.Arg!) ?? (object)Unavailable.Value;
            case "audio.group.exceptMuted": return _groups.IsExceptMuted(r.Arg!) ?? (object)Unavailable.Value;
            default: return Unavailable.Value;
        }
    }

    private object Muted(string device) => _audio.GetEndpoint(device) is { } e ? e.Muted : Unavailable.Value;
    private object Volume(string device) => _audio.GetEndpoint(device) is { } e ? (double)e.Volume : Unavailable.Value;
    private AudioApp? App(string app) { var n = AudioGroups.Normalize(app); return _audio.Apps().FirstOrDefault(a => a.App == n); }
}

/// <summary>audio.mute — mute/unmute the default mic, speakers or a named device.</summary>
public sealed class AudioMutePlugin(IAudioService audio) : IActionPlugin
{
    public PluginInfo Info { get; } = new("audio.mute", "audio");

    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var device = Param.OptString(step, "device") ?? "mic";
        var value = Param.Toggle(step, "value", out var toggle);
        var current = audio.GetEndpoint(device) ?? throw NotFound(device);
        audio.SetMute(device, toggle ? !current.Muted : value!.Value);
        return Task.FromResult(StepResult.Success);
    }

    internal static ActionException NotFound(string device) =>
        device is "mic" or "speakers" ? new("audio.no-device", device == "mic" ? "no microphone" : "no speakers") : new("audio.device-not-found", $"'{device}'");
}

/// <summary>audio.volume — set (0–100) or step (±n) the volume of a device.</summary>
public sealed class AudioVolumePlugin(IAudioService audio) : IActionPlugin
{
    public PluginInfo Info { get; } = new("audio.volume", "audio");

    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var device = Param.OptString(step, "device") ?? "speakers";
        var current = audio.GetEndpoint(device) ?? throw AudioMutePlugin.NotFound(device);
        audio.SetVolume(device, Target(step, current.Volume));
        return Task.FromResult(StepResult.Success);
    }

    internal static int Target(JsonObject step, int current)
    {
        var set = Param.OptInt(step, "set");
        var by = Param.OptInt(step, "step");
        if (set == null && by == null) throw Param.Invalid("set", "or 'step' is required");
        return Math.Clamp(set ?? current + by!.Value, 0, 100);
    }
}

/// <summary>audio.device.switch — make a device the default output/input, or cycle through a list.</summary>
public sealed class AudioDeviceSwitchPlugin(IAudioService audio) : IActionPlugin
{
    public PluginInfo Info { get; } = new("audio.device.switch", "audio");

    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var flow = (Param.OptString(step, "role") ?? "output") switch
        {
            "output" => AudioFlow.Output,
            "input" => AudioFlow.Input,
            _ => throw Param.Invalid("role", "must be output or input"),
        };
        var device = Param.OptString(step, "device");
        if (device == null)
        {
            var cycle = (step["cycle"] as JsonArray)?.Select(n => n!.GetValue<string>()).ToList();
            if (cycle is not { Count: > 0 }) throw Param.Invalid("device", "or 'cycle' is required");
            var current = audio.DefaultName(flow) ?? "";
            var i = cycle.FindIndex(c => current.Contains(c, StringComparison.OrdinalIgnoreCase));
            device = cycle[(i + 1) % cycle.Count];
        }
        audio.SetDefault(device, flow);
        return Task.FromResult(StepResult.Success);
    }
}

/// <summary>audio.app.mute — mute/unmute every session of one app (by process name).</summary>
public sealed class AudioAppMutePlugin(IAudioService audio) : IActionPlugin
{
    public PluginInfo Info { get; } = new("audio.app.mute", "audio");

    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var app = AudioGroups.Normalize(Param.String(step, "app"));
        var value = Param.Toggle(step, "value", out var toggle);
        var current = audio.Apps().FirstOrDefault(a => a.App == app) ?? throw new ActionException("audio.app-not-playing", app);
        audio.SetAppMute(app, toggle ? !current.Muted : value!.Value);
        return Task.FromResult(StepResult.Success);
    }
}

/// <summary>audio.app.volume — set/step one app's volume.</summary>
public sealed class AudioAppVolumePlugin(IAudioService audio) : IActionPlugin
{
    public PluginInfo Info { get; } = new("audio.app.volume", "audio");

    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var app = AudioGroups.Normalize(Param.String(step, "app"));
        var current = audio.Apps().FirstOrDefault(a => a.App == app) ?? throw new ActionException("audio.app-not-playing", app);
        audio.SetAppVolume(app, AudioVolumePlugin.Target(step, current.Volume));
        return Task.FromResult(StepResult.Success);
    }
}

/// <summary>audio.group.mute — mute/unmute a named group; sticky by default.</summary>
public sealed class AudioGroupMutePlugin(AudioGroups groups) : IActionPlugin
{
    public PluginInfo Info { get; } = new("audio.group.mute", "audio");

    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        groups.SetGroupMute(Param.String(step, "group"), Param.Toggle(step, "value", out _), Param.Bool(step, "sticky", true));
        return Task.FromResult(StepResult.Success);
    }
}

/// <summary>audio.group.muteExcept — mute every app that is NOT in the group (work mode); sticky by default.</summary>
public sealed class AudioGroupMuteExceptPlugin(AudioGroups groups) : IActionPlugin
{
    public PluginInfo Info { get; } = new("audio.group.muteExcept", "audio");

    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        groups.SetMuteExcept(Param.OptString(step, "group") ?? "work", Param.Toggle(step, "value", out _), Param.Bool(step, "sticky", true));
        return Task.FromResult(StepResult.Success);
    }
}
