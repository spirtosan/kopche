using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Kopche.Core.Config;
using Kopche.Core.Layout;
using Kopche.Core.Platform;
using Kopche.Core.Protocol;
using Kopche.Core.Server;
using Kopche.Core.State;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Actions;

/// <summary>Agent-driven navigation asked for by a step (profile.switch, page.switch, folder.open).</summary>
public sealed record NavigateRequest(string FromDeviceId, NavigateMessage Message, IReadOnlyList<string>? Devices);

/// <summary>
/// Runs the steps of a pressed key (docs/recipes.md §4–5): picks the branch from live state, runs steps in order
/// (flow steps <c>wait</c>, <c>remember</c>, <c>if</c>, nested <c>recipe</c>, navigation; everything else is a plugin),
/// substitutes <c>$variables</c>, reports <c>running</c>/<c>done</c>/<c>error</c>/<c>cancelled</c>, one run per key.
/// Looks are re-read before <c>done</c> so the confirming state-update reaches the deck first.
/// </summary>
public sealed class RecipeRunner
{
    private const int MaxDepth = 8;
    private static readonly HashSet<string> Containers = ["if", "recipe"];

    private readonly PluginRegistry _plugins;
    private readonly KeyLooks _looks;
    private readonly StateHub _hub;
    private readonly VarStore _vars;
    private readonly AgentOptions _options;
    private readonly EventLog _events;
    private readonly ILogger _log;
    private readonly ConcurrentDictionary<string, Run> _runs = new();
    private LayoutConfig? _layout;

    private sealed record Run(string PressId, CancellationTokenSource Cts);

    /// <summary>Raised for navigation steps; the deck server sends <c>navigate</c> to the chosen decks.</summary>
    public event Action<NavigateRequest>? Navigate;

    public RecipeRunner(PluginRegistry plugins, KeyLooks looks, StateHub hub, VarStore vars, AgentOptions options, EventLog events, ILogger<RecipeRunner> log)
    {
        _plugins = plugins;
        _looks = looks;
        _hub = hub;
        _vars = vars;
        _options = options;
        _events = events;
        _log = log;
    }

    /// <summary>Current layout: named recipes for nested steps, profiles/pages/folders for navigation.</summary>
    public void UseLayout(LayoutConfig layout) => _layout = layout;

    public bool IsRunning(string keyId) => _runs.ContainsKey(keyId);

    /// <summary>
    /// Starts the run for a press (the caller already sent <c>pending</c>). Returns the task so tests can await it.
    /// <paramref name="send"/> must be cheap and thread-safe (it queues to the session outbox).
    /// </summary>
    public Task StartAsync(string deviceId, string? locale, PressMessage press, ResolvedKey key, Action<ActionStatusMessage> send)
    {
        if (press.Kind is "down" or "up") return HoldAsync(deviceId, locale, press, key, send);
        if (_runs.TryGetValue(key.Id, out var current))
        {
            if (press.Kind == "long")
            {
                current.Cts.Cancel(); // the running press reports "cancelled" itself
                send(new ActionStatusMessage(press.Id, key.Id, "cancelled"));
            }
            else send(new ActionStatusMessage(press.Id, key.Id, "done")); // busy: a tap on a running key is ignored
            return Task.CompletedTask;
        }

        // M19: a key with an action that is turned off on the PC does nothing at all (not even its first steps).
        if (_plugins.TurnedOffIn(key, _layout?.Recipes ?? new Dictionary<string, JsonObject>()) is { } off)
        {
            _events.Add("step-result", new JsonObject { ["pressId"] = press.Id, ["keyId"] = key.Id, ["step"] = 0, ["depth"] = 0, ["do"] = off, ["ok"] = false, ["code"] = "plugin.disabled" });
            send(new ActionStatusMessage(press.Id, key.Id, "error", Error: new ActionError("plugin.disabled", ErrorTexts.Format("plugin.disabled", "", locale), null, off)));
            return Task.CompletedTask;
        }
        var (branch, steps) = PickSteps(key, press.Kind);
        var run = new Run(press.Id, new CancellationTokenSource());
        if (!_runs.TryAdd(key.Id, run)) { send(new ActionStatusMessage(press.Id, key.Id, "done")); return Task.CompletedTask; }
        return Task.Run(() => RunAsync(deviceId, locale, press, key, branch, steps, run, send));
    }

    /// <summary>
    /// Press down / up on a hold key: its one action (an <see cref="IHoldAction"/>) runs right away, never queued behind
    /// another run of the key (the "up" must not wait). Any other key ignores down / up.
    /// </summary>
    private async Task HoldAsync(string deviceId, string? locale, PressMessage press, ResolvedKey key, Action<ActionStatusMessage> send)
    {
        if (key.Actions is not [JsonObject step] || _plugins.Get(step["do"]?.GetValue<string>() ?? "") is not IHoldAction hold)
        {
            send(new ActionStatusMessage(press.Id, key.Id, "done"));
            return;
        }
        var action = step["do"]!.GetValue<string>();
        _events.Add("step-resolved", new JsonObject
        {
            ["pressId"] = press.Id, ["keyId"] = key.Id, ["branch"] = press.Kind, ["step"] = 1, ["steps"] = 1,
            ["depth"] = 0, ["do"] = action, ["params"] = step.DeepClone(), ["dryRun"] = _options.DryRun,
        });
        StepResult result;
        if (_options.DryRun) result = StepResult.Success;
        else
        {
            var ctx = new StepContext { DeviceId = deviceId, KeyId = key.Id, Locale = locale, Log = _log };
            try { result = await hold.HoldAsync(ctx, step, press.Kind == "down", CancellationToken.None); }
            catch (ActionException e) { result = StepResult.Fail(e.Code, e.Message); }
            catch (Exception e) { _log.LogError(e, "Hold {Key} crashed", key.Id); result = StepResult.Fail("internal", e.Message); }
        }
        _events.Add("step-result", new JsonObject { ["pressId"] = press.Id, ["keyId"] = key.Id, ["step"] = 1, ["depth"] = 0, ["do"] = action, ["ok"] = result.Ok, ["code"] = result.Code, ["message"] = result.Message });
        _hub.Poke();
        if (result.Ok) send(new ActionStatusMessage(press.Id, key.Id, "done"));
        else send(new ActionStatusMessage(press.Id, key.Id, "error", Error: new ActionError(result.Code ?? "internal", Clip(ErrorTexts.Format(result.Code ?? "internal", result.Message ?? "", locale), 300), 1, action)));
    }

    internal (string branch, JsonArray steps) PickSteps(ResolvedKey key, string kind)
    {
        if (kind == "long" && key.LongPress is { Count: > 0 }) return ("longPress", key.LongPress);
        if (key.On != null && key.Off != null)
        {
            // Truth: decided by the live state now, not by what the deck shows. Unavailable → "on" branch.
            return _looks.Evaluate(key.Id) is true ? ("off", key.Off) : ("on", key.On);
        }
        return ("actions", key.Actions ?? []);
    }

    /// <summary>One press being run: what the nested steps need to report progress against the top-level step.</summary>
    private sealed class RunContext
    {
        public required string DeviceId { get; init; }
        public required string? Locale { get; init; }
        public required PressMessage Press { get; init; }
        public required ResolvedKey Key { get; init; }
        public required string Branch { get; init; }
        public required Action<ActionStatusMessage> Send { get; init; }
        public required bool Multi { get; init; }
        public required bool DryRun { get; init; }
        public required CancellationToken Ct { get; init; }
        public int Step { get; set; }
        public int Steps { get; init; }

        public void Running(string text)
        {
            if (Multi) Send(new ActionStatusMessage(Press.Id, Key.Id, "running", Step, Steps, Clip(text, 120)));
        }
    }

    /// <summary>A step failed and the recipe stops (unless continueOnError on that step).</summary>
    private sealed class StepFailed(string code, string message, string action) : Exception(message)
    {
        public string Code { get; } = code;
        public string Action { get; } = action;
    }

    private async Task RunAsync(string deviceId, string? locale, PressMessage press, ResolvedKey key, string branch, JsonArray steps, Run run, Action<ActionStatusMessage> send)
    {
        var n = steps.Count;
        // Progress is shown for ≥ 2 steps, or when a single step contains others (if / recipe).
        var multi = n >= 2 || steps.OfType<JsonObject>().Any(s => Containers.Contains(s["do"]?.GetValue<string>() ?? "") || s["do"]?.GetValue<string>() == "wait"
            || _plugins.Get(s["do"]?.GetValue<string>() ?? "") is IStepsAction); // its steps show progress
        var rc = new RunContext
        {
            DeviceId = deviceId, Locale = locale, Press = press, Key = key, Branch = branch, Send = send,
            Multi = multi, DryRun = _options.DryRun, Ct = run.Cts.Token, Steps = Math.Max(n, 1),
        };
        try
        {
            if (multi) _looks.SetRunning(key.Id, true);
            for (var i = 1; i <= n; i++)
            {
                rc.Step = i;
                if (steps[i - 1] is JsonObject step) await StepAsync(rc, step, depth: 0);
            }
            if (multi) _looks.SetRunning(key.Id, false);
            _hub.Poke(); // re-read the real state now, so the confirming state-update goes out before "done"
            send(new ActionStatusMessage(press.Id, key.Id, "done", Steps: n > 0 ? n : null));
        }
        catch (StepFailed f)
        {
            if (multi) _looks.SetRunning(key.Id, false);
            _hub.Poke(); // earlier steps may have changed something
            var message = Clip(ErrorTexts.Format(f.Code, f.Message, locale), 300);
            send(new ActionStatusMessage(press.Id, key.Id, "error", Error: new ActionError(f.Code, message, rc.Step, f.Action)));
        }
        catch (OperationCanceledException)
        {
            if (multi) _looks.SetRunning(key.Id, false);
            _hub.Poke();
            send(new ActionStatusMessage(press.Id, key.Id, "cancelled"));
        }
        catch (Exception e)
        {
            _log.LogError(e, "Run of {Key} crashed", key.Id);
            send(new ActionStatusMessage(press.Id, key.Id, "error", Error: new ActionError("internal", Clip(ErrorTexts.Format("internal", e.Message, locale), 300))));
        }
        finally
        {
            _runs.TryRemove(key.Id, out _);
            if (multi) _looks.SetRunning(key.Id, false);
            run.Cts.Dispose();
        }
    }

    /// <summary>Runs one step (and, for if / recipe, the steps inside it). Throws <see cref="StepFailed"/>.</summary>
    private async Task StepAsync(RunContext rc, JsonObject raw, int depth)
    {
        rc.Ct.ThrowIfCancellationRequested();
        var action = raw["do"]?.GetValue<string>() ?? "";
        // $variables are filled in now (so "scene": "$prev" sees what remember stored a moment ago). Expressions
        // (if.cond, remember.value) and nested step lists keep their own $names: they are read when they run.
        var step = SubstituteVars(raw, action);
        _events.Add("step-resolved", new JsonObject
        {
            ["pressId"] = rc.Press.Id, ["keyId"] = rc.Key.Id, ["branch"] = rc.Branch, ["step"] = rc.Step, ["steps"] = rc.Steps,
            ["depth"] = depth, ["do"] = action, ["params"] = step.DeepClone(), ["dryRun"] = rc.DryRun,
        });
        // remember/recipe use "name" for the variable / recipe name, so it is not a display label there.
        rc.Running((action is "remember" or "recipe" ? null : StepName(step, rc.Locale)) ?? action);

        StepResult result;
        try { result = await ExecuteAsync(rc, action, step, depth); }
        catch (ActionException e) { result = StepResult.Fail(e.Code, e.Message); }
        catch (StepFailed) when (Param.OptBool(step, "continueOnError") == true) { result = StepResult.Success; }

        _events.Add("step-result", new JsonObject
        {
            ["pressId"] = rc.Press.Id, ["keyId"] = rc.Key.Id, ["step"] = rc.Step, ["depth"] = depth, ["do"] = action,
            ["ok"] = result.Ok, ["code"] = result.Code, ["message"] = result.Message,
        });
        if (result.Ok)
        {
            if (result.Message != null) _log.LogInformation("{Key} step {I} {Action}: {Note}", rc.Key.Id, rc.Step, action, result.Message);
            return;
        }
        _log.LogWarning("{Key} step {I}/{N} {Action} failed: {Code} {Message}", rc.Key.Id, rc.Step, rc.Steps, action, result.Code, result.Message);
        if (Param.OptBool(step, "continueOnError") == true) return;
        throw new StepFailed(result.Code!, result.Message ?? "", action);
    }

    private async Task<StepResult> ExecuteAsync(RunContext rc, string action, JsonObject step, int depth)
    {
        switch (action)
        {
            case "wait": return await WaitAsync(rc, step);
            case "remember":
            {
                var name = Param.String(step, "name").TrimStart('$');
                var value = EvaluateExpr(Param.OptString(step, "value") ?? "null", "value");
                _vars.Set(name, value);
                if (rc.DryRun) _log.LogInformation("DRYRUN {Key} remember ${Name} = {Value}", rc.Key.Id, name, VarStore.Text(value));
                return StepResult.Success;
            }
            case "if":
            {
                var cond = EvaluateExpr(Param.String(step, "cond"), "cond");
                var branch = cond is not Unavailable && Expr.Truthy(cond) ? step["then"] : step["else"];
                await StepsAsync(rc, branch as JsonArray, depth + 1);
                return StepResult.Success;
            }
            case "recipe":
            {
                if (depth >= MaxDepth) return StepResult.Fail("recipe.too-deep", $"recipes nested more than {MaxDepth} deep (a recipe calling itself?)");
                var name = Param.String(step, "name");
                if (_layout?.Recipes.TryGetValue(name, out var recipe) != true)
                    return StepResult.Fail("recipe.not-found", $"'{name}'");
                var values = (step["params"] as JsonObject)?.ToDictionary(p => p.Key, p => p.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : p.Value?.ToJsonString() ?? "")
                             ?? new Dictionary<string, string>();
                var r = (JsonObject)LayoutConfig.Substitute(recipe!, values);
                JsonArray? steps;
                if (r["on"] is JsonArray on && r["off"] is JsonArray off)
                {
                    var state = r["state"]?.GetValue<string>();
                    var v = state == null ? null : EvaluateExpr(state, "state");
                    steps = v is not Unavailable && Expr.Truthy(v) ? off : on;
                }
                else steps = r["actions"] as JsonArray;
                await StepsAsync(rc, steps, depth + 1);
                return StepResult.Success;
            }
            case "profile.switch" or "page.switch" or "folder.open":
                return NavigateStep(rc, action, step);
            case "folder.back":
                return StepResult.Fail("plugin.unknown", "'folder.back' from a recipe is not supported yet (the back key works)");
        }

        var plugin = _plugins.Get(action);
        if (plugin == null) return StepResult.Fail("plugin.unknown", $"'{action}'");
        if (!_plugins.IsEnabled(plugin)) return StepResult.Fail("plugin.disabled", $"'{action}' (settings.json → plugins.enabled)");

        var ctx = new StepContext { DeviceId = rc.DeviceId, KeyId = rc.Key.Id, Locale = rc.Locale, Log = _log };
        if (plugin is IStepsAction expander)
        {
            if (depth >= MaxDepth) return StepResult.Fail("recipe.too-deep", $"steps nested more than {MaxDepth} deep");
            await StepsAsync(rc, expander.Steps(ctx, step), depth + 1);
            return StepResult.Success;
        }
        if (rc.DryRun)
        {
            _log.LogInformation("DRYRUN {Key} step {I}/{N} {Action} {Params}", rc.Key.Id, rc.Step, rc.Steps, action, step.ToJsonString());
            return StepResult.Success;
        }

        var timeoutMs = Param.OptInt(step, "timeoutMs") ?? plugin.Info.DefaultTimeoutMs;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(rc.Ct);
        timeout.CancelAfter(timeoutMs);
        try
        {
            return await plugin.ExecuteAsync(ctx, step, timeout.Token);
        }
        catch (ActionException e) { return StepResult.Fail(e.Code, e.Message); }
        catch (OperationCanceledException) when (!rc.Ct.IsCancellationRequested) { return StepResult.Fail("step.timeout", $"{timeoutMs} ms"); }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            _log.LogError(e, "{Action} threw", action);
            return StepResult.Fail("internal", e.Message);
        }
    }

    private async Task StepsAsync(RunContext rc, JsonArray? steps, int depth)
    {
        foreach (var s in steps ?? [])
            if (s is JsonObject o) await StepAsync(rc, o, depth);
    }

    /// <summary>wait: cancellable; long waits count down once a second in the progress text.</summary>
    private async Task<StepResult> WaitAsync(RunContext rc, JsonObject step)
    {
        var ms = Math.Max(0, Param.OptInt(step, "ms") ?? 0);
        if (rc.DryRun) { _log.LogInformation("DRYRUN {Key} wait {Ms} ms (skipped)", rc.Key.Id, ms); return StepResult.Success; }
        var name = StepName(step, rc.Locale);
        if (ms < 2000) { await Task.Delay(ms, rc.Ct); return StepResult.Success; }
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        var shown = -1;
        while (true)
        {
            var left = end - DateTime.UtcNow;
            if (left <= TimeSpan.Zero) return StepResult.Success;
            var secs = (int)Math.Ceiling(left.TotalSeconds);
            if (secs != shown) { shown = secs; rc.Running(name != null ? $"{secs}s · {name}" : $"{secs}s"); } // number first: keys cut long text
            // Sleep until the next whole second (at least 50 ms: timers can't wait less than ~15 ms anyway).
            var untilNext = left - TimeSpan.FromSeconds(secs - 1);
            await Task.Delay(untilNext < TimeSpan.FromMilliseconds(50) ? TimeSpan.FromMilliseconds(50) : untilNext, rc.Ct);
        }
    }

    private StepResult NavigateStep(RunContext rc, string action, JsonObject step)
    {
        var profiles = _layout?.Profiles.OfType<JsonObject>().ToList() ?? [];
        string? Id(JsonNode? n) => n?["id"]?.GetValue<string>();
        JsonObject? profile;
        string? pageId = null, folderId = null;
        switch (action)
        {
            case "profile.switch":
                var pid = Param.String(step, "profile");
                profile = profiles.FirstOrDefault(p => Id(p) == pid);
                if (profile == null) return StepResult.Fail("nav.not-found", $"profile '{pid}'");
                if (Param.OptString(step, "page") is { } pg) pageId = pg;
                break;
            case "page.switch":
                pageId = Param.String(step, "page");
                var page = pageId;
                profile = Param.OptString(step, "profile") is { } p1
                    ? profiles.FirstOrDefault(p => Id(p) == p1)
                    : profiles.FirstOrDefault(p => (p["pages"] as JsonArray ?? []).Any(x => Id(x) == page));
                if (profile == null) return StepResult.Fail("nav.not-found", $"page '{pageId}'");
                break;
            default: // folder.open
                folderId = Param.String(step, "folder");
                var folder = folderId;
                profile = profiles.FirstOrDefault(p => (p["folders"] as JsonArray ?? []).Any(x => Id(x) == folder));
                if (profile == null) return StepResult.Fail("nav.not-found", $"folder '{folderId}'");
                break;
        }
        IReadOnlyList<string>? devices = step["devices"] switch
        {
            null => [rc.DeviceId],
            JsonValue v when v.GetValue<string>() == "this" => [rc.DeviceId],
            JsonValue v when v.GetValue<string>() == "all" => null,
            JsonArray a => a.Select(x => x!.GetValue<string>()).ToList(),
            _ => throw Param.Invalid("devices", "must be \"this\", \"all\" or a list of device ids"),
        };
        if (rc.DryRun) _log.LogInformation("DRYRUN {Key} {Action} (navigation still happens: it only moves decks)", rc.Key.Id, action);
        Navigate?.Invoke(new NavigateRequest(rc.DeviceId, new NavigateMessage(Id(profile)!, pageId, folderId, "recipe"), devices));
        return StepResult.Success;
    }

    private object? EvaluateExpr(string text, string param)
    {
        Expr e;
        try { e = Expr.Parse(text); }
        catch (ExprException x) { throw Param.Invalid(param, $"'{text}': {x.Message}"); }
        return e.Evaluate(_hub.Read, _vars.Get);
    }

    /// <summary>Replaces <c>$name</c> of known variables in string parameters (not in if.cond/then/else or remember.value).</summary>
    private JsonObject SubstituteVars(JsonObject step, string action)
    {
        var all = _vars.All;
        if (all.Count == 0) return step;
        var values = all.ToDictionary(p => p.Key, p => VarStore.Text(p.Value));
        var copy = new JsonObject();
        foreach (var (k, v) in step)
        {
            var own = action switch { "if" => k is "cond" or "then" or "else", "remember" => k == "value", _ => false };
            copy[k] = own || v == null ? v?.DeepClone() : LayoutConfig.Substitute(v, values);
        }
        return copy;
    }

    private static string? StepName(JsonObject step, string? locale) => LayoutBuilder.Localize(step["name"], locale);

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
