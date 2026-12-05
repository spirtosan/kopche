using System.Text.Json.Nodes;
using Kopche.Core.Editor;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Kopche.Plugins.Obs;

/// <summary>
/// M12b: scene keys are normal keys the person owns. This keeps them right without asking:
/// <list type="bullet">
/// <item>A layout's <c>{ "generate": "obs.scenes" }</c> entry (the shipped stream tab, older layouts) becomes one normal
/// key per OBS scene in the same squares, once OBS's scenes are known (same key ids as before, so nothing moves). After
/// that a new OBS scene adds no key: it gets one by its tick in "OBS scenes".</item>
/// <item>A scene renamed in OBS (also while Kopche was closed) is followed: the keys showing it get the new name.</item>
/// </list>
/// Automatic upkeep: written like an editor change, but not undoable.
/// </summary>
public sealed class ObsSceneKeyKeeper(ObsSceneKeys scenes, ILayoutStore layout, ILogger<ObsSceneKeyKeeper> log) : IHostedService
{
    public Task StartAsync(CancellationToken ct)
    {
        scenes.Renamed += renamed => _ = Run(() => FollowAsync(renamed));
        scenes.Changed += () => _ = Run(ConvertAsync);
        scenes.Sync();         // OBS may have sent its scenes before we listened
        _ = Run(ConvertAsync); // the cached scene list may already be known
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    private async Task Run(Func<Task> work)
    {
        try { await work(); }
        catch (Exception e) { log.LogWarning("OBS scene keys: {Msg}", e.Message); }
    }

    internal Task ConvertAsync()
    {
        var known = scenes.Known;
        if (known.Count == 0) return Task.CompletedTask; // not seen OBS yet: leave the entry until we know the scenes
        return layout.EditAsync("OBS scene keys turned into normal keys", root =>
        {
            var changed = false;
            var keys = root["keys"] as JsonObject ?? (JsonObject)(root["keys"] = new JsonObject());
            foreach (var container in LayoutEditor.Containers(root).ToList())
                for (var i = container.Count - 1; i >= 0; i--)
                {
                    if (container[i] is not JsonObject { } entry || entry["generate"]?.GetValue<string>() != "obs.scenes") continue;
                    var template = entry["template"]?.GetValue<string>();
                    container.RemoveAt(i);
                    var at = i;
                    foreach (var s in known)
                    {
                        var id = ObsSceneKeys.KeyId(s);
                        if (LayoutEditor.IsPlaced(root, id)) continue; // already a key somewhere
                        keys[id] = template != null
                            ? new JsonObject { ["template"] = template, ["params"] = new JsonObject { ["scene"] = s.Name } }
                            : ObsSceneKeys.Def(s.Name);
                        container.Insert(at++, id);
                    }
                    changed = true;
                    log.LogInformation("OBS scene keys: the automatic entry became {Count} normal keys", at - i);
                }
            return changed;
        }, undoable: false);
    }

    internal Task FollowAsync(IReadOnlyList<(string Old, string New)> renamed) =>
        layout.EditAsync("OBS scenes renamed: " + string.Join(", ", renamed.Select(r => $"{r.Old} → {r.New}")), root =>
        {
            var changed = false;
            foreach (var (id, node) in (root["keys"] as JsonObject ?? []).ToList())
            {
                if (node is not JsonObject def) continue;
                foreach (var (oldName, newName) in renamed)
                {
                    if (ObsSceneKeys.SceneOf(def) == oldName)
                    {
                        // A plain scene key: new name in the step, the state and (when it showed the scene name) the label.
                        var label = def["label"];
                        var fresh = ObsSceneKeys.Def(newName);
                        def["actions"] = fresh["actions"]!.DeepClone();
                        def["state"] = fresh["state"]!.DeepClone();
                        def["dynamic"] = fresh["dynamic"]!.DeepClone();
                        if (label is JsonValue v && v.TryGetValue<string>(out var text) && text == oldName) def["label"] = newName;
                        changed = true;
                    }
                    else if (def["params"] is JsonObject ps && ps["scene"]?.GetValue<string>() == oldName && def["template"] != null)
                    {
                        ps["scene"] = newName; // a scene key made from a template
                        changed = true;
                    }
                }
            }
            return changed;
        }, undoable: false);
}
