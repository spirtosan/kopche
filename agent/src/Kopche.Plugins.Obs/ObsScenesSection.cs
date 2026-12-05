using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Editor;

namespace Kopche.Plugins.Obs;

/// <summary>
/// The editors' "OBS scenes" section (M12, M12b). <c>section</c> answers
/// <c>{ connected, needsSetup, scenes[], slots[]{ id, name, scene?, builtIn, found }, keys{ scene: [keyId] }, missing[]{ keyId, scene } }</c>:
/// <c>found</c> = the slot's scene exists in OBS now (unknown while OBS is closed → true); <c>keys</c> = the scene keys
/// on the deck per scene; <c>missing</c> = scene keys whose scene OBS no longer has; <c>needsSetup</c> = OBS is
/// connected and no slot is chosen yet (the editors show a dot on "OBS scenes").
/// <c>section-change</c> takes <c>change</c>:
/// slots — <c>{ action: set, slot, scene }</c> (scene null = empty), <c>{ action: add, name }</c> → <c>{ slot }</c>,
/// <c>{ action: rename, slot, name }</c>, <c>{ action: delete, slot }</c> (not the 4 built-in ones);
/// keys — <c>{ action: key-on, scene, profileId, pageId? }</c> → <c>{ keyId }</c> (a normal key in the next free square
/// of that tab/page; nothing else moves), <c>{ action: key-off, scene }</c> (its keys go, everywhere),
/// <c>{ action: remove-key, keyId }</c> (a scene key, e.g. one whose scene is gone).
/// </summary>
public sealed class ObsScenesSection(ObsClient obs, ObsSlots slots) : IEditorSection
{
    public string Id => "obs.scenes";

    public JsonObject Get(string? locale, ILayoutStore layout)
    {
        var scenes = obs.Scenes;
        var known = scenes is { Count: > 0 };
        var keys = new JsonObject();
        var missing = new JsonArray();
        foreach (var (id, scene) in SceneKeys(layout.Read()))
        {
            if (known && scenes!.All(s => s.Name != scene)) missing.Add(new JsonObject { ["keyId"] = id, ["scene"] = scene });
            else ((keys[scene] as JsonArray) ?? (JsonArray)(keys[scene] = new JsonArray())).Add(id);
        }
        var all = slots.All;
        return new JsonObject
        {
            ["connected"] = obs.IsConnected,
            ["needsSetup"] = obs.IsConnected && all.Where(s => ObsSlots.BuiltIn.Contains(s.Id)).All(s => s.Scene == null),
            ["scenes"] = new JsonArray((scenes ?? []).Select(s => (JsonNode)JsonValue.Create(s.Name)!).ToArray()),
            ["slots"] = new JsonArray(all.Select(s => (JsonNode)WithScene(s.Scene, new JsonObject
            {
                ["id"] = s.Id,
                ["name"] = s.NameIn(locale),
                ["builtIn"] = ObsSlots.BuiltIn.Contains(s.Id),
                ["found"] = s.Scene == null || !known || scenes!.Any(x => x.Name == s.Scene),
            })).ToArray()),
            ["keys"] = keys,
            ["missing"] = missing,
        };
    }

    /// <summary>An empty slot has no "scene" field (not null).</summary>
    private static JsonObject WithScene(string? scene, JsonObject o)
    {
        if (scene != null) o["scene"] = scene;
        return o;
    }

    /// <summary>Plain scene keys that are on some page or in some folder: (key id, scene name).</summary>
    internal static IEnumerable<(string Id, string Scene)> SceneKeys(JsonObject root) =>
        (root["keys"] as JsonObject ?? []).Select(k => (k.Key, Scene: ObsSceneKeys.SceneOf(k.Value as JsonObject)))
            .Where(k => k.Scene != null && LayoutEditor.IsPlaced(root, k.Key)).Select(k => (k.Key, k.Scene!)).ToList();

    public async Task<JsonObject?> ChangeAsync(JsonObject change, string? locale, ILayoutStore layout)
    {
        string Str(string field) => change[field]?.GetValue<string>() is { Length: > 0 } v ? v : throw new EditException("edit.invalid", $"'{field}' is missing");
        switch (change["action"]?.GetValue<string>())
        {
            case "set":
                var scene = change["scene"]?.GetValue<string>();
                if (scene != null && obs.Scenes is { Count: > 0 } known && known.All(s => s.Name != scene))
                    throw new EditException("edit.invalid", $"OBS has no scene '{scene}'");
                slots.SetScene(Str("slot"), scene);
                return null;
            case "add":
                return new JsonObject { ["slot"] = slots.Add(Str("name")) };
            case "rename":
                slots.Rename(Str("slot"), Str("name"));
                return null;
            case "delete":
                slots.Delete(Str("slot"));
                return null;
            case "key-on":
            {
                var name = Str("scene");
                if (obs.Scenes is { Count: > 0 } all && all.All(s => s.Name != name)) throw new EditException("edit.invalid", $"OBS has no scene '{name}'");
                var profileId = Str("profileId");
                var pageId = change["pageId"]?.GetValue<string>();
                string? keyId = null;
                await layout.EditAsync($"scene key on: {name}", root =>
                {
                    if (SceneKeys(root).FirstOrDefault(k => k.Scene == name) is { Id: not null } have) { keyId = have.Id; return false; }
                    var container = LayoutEditor.Container(root, profileId, pageId, null);
                    var keysObj = root["keys"] as JsonObject ?? (JsonObject)(root["keys"] = new JsonObject());
                    // The same id the automatic keys had (from OBS's uuid), so a key turned off and on again is the same key.
                    var uuidId = obs.Scenes?.FirstOrDefault(s => s.Name == name) is { } sc ? ObsSceneKeys.KeyId(sc) : null;
                    keyId = uuidId != null && !keysObj.ContainsKey(uuidId) ? uuidId : LayoutEditor.NewId(root);
                    keysObj[keyId] = ObsSceneKeys.Def(name);
                    container.Add(keyId);
                    return true;
                }, undoable: true);
                return new JsonObject { ["keyId"] = keyId };
            }
            case "key-off":
            {
                var name = Str("scene");
                await layout.EditAsync($"scene key off: {name}", root =>
                    SceneKeys(root).Where(k => k.Scene == name).ToList().Aggregate(false, (any, k) => LayoutEditor.RemoveEverywhere(root, k.Id) | any), undoable: true);
                return null;
            }
            case "remove-key":
            {
                var id = Str("keyId");
                var removed = await layout.EditAsync($"scene key removed: {id}", root =>
                    SceneKeys(root).Any(k => k.Id == id) && LayoutEditor.RemoveEverywhere(root, id), undoable: true);
                if (!removed) throw new EditException("edit.not-found", $"scene key '{id}'");
                return null;
            }
            default:
                throw new EditException("edit.invalid", "change.action must be set, add, rename, delete, key-on, key-off or remove-key");
        }
    }
}

/// <summary>
/// <c>obs.slots</c>: the scene slots by name (for the Go live / BRB / "show a slot" forms). The variants start with one
/// extra choice: <c>obs.slots.stay</c> ("stay": the scene on now), <c>obs.slots.stop</c> ("now": stop right away),
/// <c>obs.slots.back</c> ("back": where I was).
/// </summary>
public sealed class ObsSlotsOptions(ObsSlots slots, string id = "obs.slots", string? extra = null, (string en, string bg, string ru) extraName = default) : IOptionsSource
{
    public string Id => id;

    public Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct) => GetAsync(null, ct);

    public Task<IReadOnlyList<OptionItem>> GetAsync(string? locale, CancellationToken ct)
    {
        var list = new List<OptionItem>();
        if (extra != null) list.Add(new OptionItem(extra, Lang.Pick(locale, extraName)));
        list.AddRange(slots.All.Select(s => new OptionItem(s.Id, s.Scene != null ? $"{s.NameIn(locale)} ({s.Scene})" : s.NameIn(locale))));
        return Task.FromResult<IReadOnlyList<OptionItem>>(list);
    }
}
