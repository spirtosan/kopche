using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Platform;

namespace Kopche.Plugins.Obs;

/// <summary>
/// M12 show actions built on the scene slots ("OBS scenes" in the editors). Each one works out its steps when
/// pressed (<see cref="IStepsAction"/>): the key shows progress and a countdown, and a long press cancels.
/// </summary>
internal static class ShowSteps
{
    public static JsonObject Name(string en, string bg, string ru) => new() { ["en"] = en, ["bg"] = bg, ["ru"] = ru };

    public static JsonObject Scene(string slot, JsonObject name, bool required = false) =>
        new() { ["do"] = "obs.scene", ["role"] = slot, ["required"] = required, ["name"] = name };

    public static JsonObject SceneByName(string scene, JsonObject name) => new() { ["do"] = "obs.scene", ["scene"] = scene, ["name"] = name };

    /// <summary>Mic on/off; a PC without a microphone still goes live / BRB (continueOnError).</summary>
    public static JsonObject Mic(bool mute) => new()
    {
        ["do"] = "audio.mute", ["device"] = "mic", ["value"] = mute, ["continueOnError"] = true,
        ["name"] = mute ? Name("Mic off", "Без микрофон", "Без микрофона") : Name("Mic on", "Микрофон", "Микрофон"),
    };

    public static void NeedObs(ObsClient obs)
    {
        if (!obs.IsConnected) throw new ActionException("obs.not-running", "OBS is not running (or its WebSocket server is off)");
    }
}

/// <summary>
/// obs.golive — not live: (scene of slot <c>start</c>, or stay where you are: "stay") → start the stream → (mic on).
/// Live: (show slot <c>end</c> for <c>seconds</c>, or "now" = stop at once) → stop the stream.
/// </summary>
public sealed class ObsGoLivePlugin(ObsClient obs, ObsSlots slots) : ObsAction(obs, "obs.golive"), IStepsAction
{
    public JsonArray Steps(StepContext ctx, JsonObject step)
    {
        ShowSteps.NeedObs(Obs);
        var list = new JsonArray();
        if (!Obs.Streaming)
        {
            var start = Param.OptString(step, "start") ?? "starting";
            if (start != "stay") list.Add(ShowSteps.Scene(start, ShowSteps.Name("Starting scene", "Начална сцена", "Начальная сцена")));
            list.Add(new JsonObject { ["do"] = "obs.stream", ["action"] = "start", ["name"] = ShowSteps.Name("Start stream", "Пускане", "Запуск") });
            if (Param.Bool(step, "mic", true)) list.Add(ShowSteps.Mic(mute: false));
        }
        else
        {
            var end = Param.OptString(step, "end") ?? "ending";
            if (end != "now" && slots.Resolve(end) != null)
            {
                list.Add(ShowSteps.Scene(end, ShowSteps.Name("Ending scene", "Финална сцена", "Финальная сцена")));
                var seconds = Math.Clamp(Param.OptInt(step, "seconds") ?? 10, 0, 600);
                if (seconds > 0) list.Add(new JsonObject { ["do"] = "wait", ["ms"] = seconds * 1000, ["name"] = ShowSteps.Name("Ending…", "Край…", "Конец…") });
            }
            list.Add(new JsonObject { ["do"] = "obs.stream", ["action"] = "stop", ["name"] = ShowSteps.Name("Stop stream", "Спиране", "Остановка") });
        }
        return list;
    }

    public override Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct) =>
        throw new ActionException("internal", "obs.golive runs as steps");
}

/// <summary>
/// obs.brb — first press: show slot <c>slot</c> (must be chosen), mic off (<c>mute</c>). Second press (that slot is
/// live): back to where you were ("back"; the main slot if unknown) or to slot <c>back</c>, mic on again.
/// </summary>
public sealed class ObsBrbPlugin(ObsClient obs, ObsSlots slots) : ObsAction(obs, "obs.brb"), IStepsAction
{
    private readonly ConcurrentDictionary<string, string> _was = new(); // key id → scene before BRB

    public JsonArray Steps(StepContext ctx, JsonObject step)
    {
        ShowSteps.NeedObs(Obs);
        var slot = Param.OptString(step, "slot") ?? "brb";
        var mute = Param.Bool(step, "mute", true);
        var brbScene = slots.Resolve(slot);
        var list = new JsonArray();
        if (brbScene == null || Obs.Scene != brbScene)
        {
            if (Obs.Scene is { } now) _was[ctx.KeyId] = now;
            list.Add(ShowSteps.Scene(slot, ShowSteps.Name("BRB scene", "BRB сцена", "Сцена BRB"), required: true));
            if (mute) list.Add(ShowSteps.Mic(mute: true));
        }
        else
        {
            var back = Param.OptString(step, "back") ?? "back";
            var name = ShowSteps.Name("Back to the scene", "Обратно", "Вернулся");
            if (back != "back") list.Add(ShowSteps.Scene(back, name, required: true));
            else if (_was.TryGetValue(ctx.KeyId, out var was) && was != brbScene && (Obs.Scenes is not { Count: > 0 } all || all.Any(s => s.Name == was)))
                list.Add(ShowSteps.SceneByName(was, name));
            else list.Add(ShowSteps.Scene("main", name, required: true));
            if (mute) list.Add(ShowSteps.Mic(mute: false));
        }
        return list;
    }

    public override Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct) =>
        throw new ActionException("internal", "obs.brb runs as steps");
}

/// <summary>obs.slot — show the scene chosen for a slot (amber while it is live).</summary>
public sealed class ObsSlotPlugin(ObsClient obs, ObsSlots slots) : ObsAction(obs, "obs.slot")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var slot = Param.String(step, "slot");
        if (slots.Resolve(slot) is not { } scene)
            return StepResult.Fail("obs.role-not-set", $"no scene chosen for '{slots.Get(slot)?.NameIn(ctx.Locale) ?? slot}' (Edit keys → OBS scenes)");
        await Obs.RequestAsync("SetCurrentProgramScene", new JsonObject { ["sceneName"] = scene }, ct);
        await ConfirmAsync(() => Obs.Scene == scene, ct);
        return StepResult.Success;
    }
}
