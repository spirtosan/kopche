using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Platform;
using Kopche.Core.State;

namespace Kopche.Plugins.Builtin;

// M5 actions (docs/plugins.md): run, http.request, keys.send, text.type, clipboard.set, system.sleep/shutdown/restart,
// system.screenshot. Risky ones (safety system / focused-window) are off until settings.json plugins.enabled turns them on.

/// <summary>run — a command line (cmd / powershell / a program). Off by default: it can do anything.</summary>
public sealed class RunPlugin(ISystemService system) : IActionPlugin
{
    public PluginInfo Info { get; } = new("run", "system", Safety: "system", EnabledByDefault: false, DefaultTimeoutMs: 30000);

    public async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var shell = Param.OptString(step, "shell") ?? "cmd";
        if (shell is not ("cmd" or "powershell" or "none")) throw Param.Invalid("shell", "must be cmd, powershell or none");
        var wait = Param.Bool(step, "wait", false);
        var code = await system.RunAsync(Param.String(step, "command"), shell, Param.Bool(step, "hidden", true), wait, ct);
        if (wait && code is not (null or 0)) return StepResult.Fail("run.failed", $"exit code {code}");
        return StepResult.Success;
    }
}

/// <summary>http.request — calls a web address (webhooks, Home Assistant, a local API). Fails on a non-2xx answer.</summary>
public sealed class HttpRequestPlugin : IActionPlugin
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan }; // the step timeout applies
    public PluginInfo Info { get; } = new("http.request", "net", DefaultTimeoutMs: 10000);

    public async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var url = Param.String(step, "url");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ActionException("url.invalid", url);
        var method = (Param.OptString(step, "method") ?? "GET").ToUpperInvariant();
        using var req = new HttpRequestMessage(new HttpMethod(method), uri);
        switch (step["body"])
        {
            case null: break;
            case JsonValue v when v.TryGetValue<string>(out var s): req.Content = new StringContent(s, Encoding.UTF8, "text/plain"); break;
            case var node: req.Content = new StringContent(node.ToJsonString(), Encoding.UTF8, "application/json"); break;
        }
        if (step["headers"] is JsonObject headers)
            foreach (var (name, value) in headers)
            {
                var text = value?.ToString() ?? "";
                if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) && req.Content != null)
                    req.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(text);
                else if (!req.Headers.TryAddWithoutValidation(name, text))
                    req.Content?.Headers.TryAddWithoutValidation(name, text);
            }
        HttpResponseMessage resp;
        try { resp = await Http.SendAsync(req, ct); }
        catch (HttpRequestException e) { return StepResult.Fail("http.failed", $"{uri.Host}: {e.Message}"); }
        using (resp)
        {
            var status = (int)resp.StatusCode;
            var expected = Param.OptInt(step, "expectStatus");
            var ok = expected != null ? status == expected : status is >= 200 and < 300;
            return ok ? StepResult.Success : StepResult.Fail("http.failed", $"{uri.Host} answered {status}");
        }
    }
}

/// <summary>keys.send — a key combination to the focused window. Off by default (games / anti-cheat).</summary>
public sealed class KeysSendPlugin(IInputService input) : IActionPlugin
{
    public PluginInfo Info { get; } = new("keys.send", "input", Safety: "focused-window", EnabledByDefault: false);

    public async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var hold = Param.OptInt(step, "holdMs") ?? 30;
        if (hold is < 0 or > 3000) throw Param.Invalid("holdMs", "must be 0…3000");
        await input.SendKeysAsync(Param.String(step, "keys"), hold, ct);
        return StepResult.Success;
    }
}

/// <summary>text.type — types text into the focused window. Off by default.</summary>
public sealed class TextTypePlugin(IInputService input) : IActionPlugin
{
    public PluginInfo Info { get; } = new("text.type", "input", Safety: "focused-window", EnabledByDefault: false, DefaultTimeoutMs: 30000);

    public async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var delay = Param.OptInt(step, "delayMs") ?? 0;
        if (delay is < 0 or > 1000) throw Param.Invalid("delayMs", "must be 0…1000");
        await input.TypeTextAsync(Param.OptString(step, "text") ?? "", delay, ct);
        return StepResult.Success;
    }
}

/// <summary>clipboard.set — puts text on the clipboard (direct, on by default).</summary>
public sealed class ClipboardSetPlugin(IInputService input) : IActionPlugin
{
    public PluginInfo Info { get; } = new("clipboard.set", "input");

    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        input.SetClipboard(Param.OptString(step, "text") ?? "");
        return Task.FromResult(StepResult.Success);
    }
}

/// <summary>
/// system.sleep / shutdown / restart — off by default. <c>delaySec</c> (0…600) waits first; a long-press on the
/// running key cancels during the wait. Templates put these on long-press as the confirmation.
/// </summary>
public sealed class PowerPlugin(string action, ISystemService system) : IActionPlugin
{
    public PluginInfo Info { get; } = new($"system.{action}", "system", Safety: "system", EnabledByDefault: false, DefaultTimeoutMs: 615_000);

    public async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var delay = Param.OptInt(step, "delaySec") ?? 0;
        if (delay is < 0 or > 600) throw Param.Invalid("delaySec", "must be 0…600");
        if (delay > 0) await Task.Delay(TimeSpan.FromSeconds(delay), ct);
        system.Power(action);
        return StepResult.Success;
    }
}

/// <summary>system.screenshot — mode snip (Windows' snipping overlay) or file (PNG in a folder, default Pictures\Screenshots).</summary>
public sealed class ScreenshotPlugin(ISystemService system) : IActionPlugin
{
    public PluginInfo Info { get; } = new("system.screenshot", "system");

    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var mode = Param.OptString(step, "mode") ?? "snip";
        if (mode is not ("snip" or "file")) throw Param.Invalid("mode", "must be snip or file");
        var path = system.Screenshot(mode, null);
        return Task.FromResult(path != null ? new StepResult(true, Message: $"saved {path}") : StepResult.Success);
    }
}

/// <summary>
/// system.camera — Windows' own camera switch for this user ("Let apps access your camera"): off = no program gets the
/// camera (the light stays off), OBS included. <c>action</c> toggle (default) / on / off. State <c>system.camera</c>.
/// </summary>
public sealed class CameraPlugin(ICameraPrivacy camera) : IActionPlugin
{
    public PluginInfo Info { get; } = new("system.camera", "system", DefaultTimeoutMs: 20000);

    public async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var now = camera.Allowed ?? throw new ActionException("system.unsupported", "This PC can't tell whether the camera is on");
        var want = (Param.OptString(step, "action") ?? "toggle") switch
        {
            "toggle" => !now,
            "on" => true,
            "off" => false,
            var other => throw Param.Invalid("action", $"'{other}' must be toggle, on or off"),
        };
        await camera.SetAsync(want, ct);
        return StepResult.Success;
    }
}

/// <summary>system.* state: <c>system.camera</c> = programs may use the camera (unavailable when this PC can't tell).</summary>
public sealed class SystemStateProvider : IStateProvider
{
    private readonly ICameraPrivacy _camera;

    public SystemStateProvider(ICameraPrivacy camera)
    {
        _camera = camera;
        camera.Changed += () => Changed?.Invoke();
    }

    public string Root => "system";
    public event Action? Changed;

    public string? Check(StateRef r) =>
        r.Name != "system.camera" ? $"unknown state key '{r.Name}'" : r.Arg != null ? "'system.camera' takes no argument" : null;

    public object? Read(StateRef r) => _camera.Allowed is { } v ? v : Unavailable.Value;
}
