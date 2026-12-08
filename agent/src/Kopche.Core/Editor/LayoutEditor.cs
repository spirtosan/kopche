using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Layout;
using Kopche.Core.Protocol;

namespace Kopche.Core.Editor;

public sealed class EditException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// Changes a layout file's JSON (the raw file, not the expanded layout) the way the deck's editor asks
/// (docs/recipes.md §5). Pure: no files, no network, so every rule is unit-tested.
/// </summary>
public static class LayoutEditor
{
    /// <summary>The key list of a page (an overflow page "p1.2" means page "p1") or a folder.</summary>
    public static JsonArray Container(JsonObject root, string? profileId, string? pageId, string? folderId)
    {
        var profile = (root["profiles"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(p => p["id"]?.GetValue<string>() == profileId)
            ?? throw new EditException("edit.not-found", $"tab '{profileId}'");
        if (IsChat(profile)) throw new EditException("edit.chat-tab", "");
        JsonObject? box;
        if (folderId != null)
            box = (profile["folders"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(f => f["id"]?.GetValue<string>() == folderId)
                ?? throw new EditException("edit.not-found", $"folder '{folderId}'");
        else
        {
            var basePage = pageId?.Split('.')[0];
            var pages = profile["pages"] as JsonArray ?? (JsonArray)(profile["pages"] = new JsonArray());
            box = pages.OfType<JsonObject>().FirstOrDefault(p => p["id"]?.GetValue<string>() == basePage);
            if (box == null && pages.Count == 0) pages.Add(box = new JsonObject { ["id"] = basePage ?? "p1" }); // an empty tab
            if (box == null) throw new EditException("edit.not-found", $"page '{pageId}'");
        }
        return box["keys"] as JsonArray ?? (JsonArray)(box["keys"] = new JsonArray());
    }

    private static string? RefId(JsonNode? r) => r switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonObject o => o["key"]?.GetValue<string>(),
        _ => null,
    };

    private static JsonObject Keys(JsonObject root) => root["keys"] as JsonObject ?? (JsonObject)(root["keys"] = new JsonObject());

    public static string NewId(JsonObject root)
    {
        var keys = Keys(root);
        while (true)
        {
            var id = "k-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(3)).ToLowerInvariant();
            if (!keys.ContainsKey(id)) return id;
        }
    }

    /// <summary>Adds a new key at the end of the container (it flows into the first free cell).</summary>
    public static string Add(JsonObject root, JsonArray container, JsonObject def)
    {
        var id = NewId(root);
        Keys(root)[id] = def;
        container.Add(id);
        return id;
    }

    /// <summary>
    /// M13: a copy of key <paramref name="keyId"/> (any tab) at the end of <paramref name="container"/> in tab
    /// <paramref name="toProfileId"/>. The copy has its own id, so changing one never changes the other. A folder key
    /// gets its own copy of the folder (and of the keys inside, folders in folders too) in the target tab.
    /// </summary>
    public static string Copy(JsonObject root, string keyId, string? toProfileId, JsonArray container)
    {
        if (Keys(root)[keyId] is not JsonObject src) throw new EditException("edit.not-found", $"key '{keyId}'");
        var id = CopyDef(root, src, Profile(root, toProfileId), 0);
        container.Add(id);
        return id;
    }

    private static string CopyDef(JsonObject root, JsonObject src, JsonObject toProfile, int depth)
    {
        if (depth > 8) throw new EditException("edit.invalid", "folders inside folders go too deep");
        var def = (JsonObject)src.DeepClone();
        var id = NewId(root);
        Keys(root)[id] = def; // reserve the id before copying what is inside
        if (def["folder"]?.GetValue<string>() is { } folderId)
        {
            var folder = Profiles(root).OfType<JsonObject>().SelectMany(p => List(p, "folders")).OfType<JsonObject>()
                .FirstOrDefault(f => f["id"]?.GetValue<string>() == folderId);
            if (folder == null) def.Remove("folder");
            else
            {
                var newFolderId = RandomId("f-", x => Profiles(root).OfType<JsonObject>().SelectMany(p => List(p, "folders")).OfType<JsonObject>()
                    .Any(f => f["id"]?.GetValue<string>() == x));
                var copy = (JsonObject)folder.DeepClone();
                copy["id"] = newFolderId;
                var keys = new JsonArray();
                copy["keys"] = keys;
                List(toProfile, "folders", create: true).Add(copy);
                foreach (var r in folder["keys"] as JsonArray ?? [])
                {
                    if (RefId(r) is not { } inner || Keys(root)[inner] is not JsonObject innerDef) continue;
                    var innerId = CopyDef(root, innerDef, toProfile, depth + 1);
                    if (r is JsonObject o) { var pinned = (JsonObject)o.DeepClone(); pinned["key"] = innerId; keys.Add(pinned); }
                    else keys.Add(JsonValue.Create(innerId));
                }
                def["folder"] = newFolderId;
            }
        }
        return id;
    }

    /// <summary>Takes the key off this page/folder; its definition (and a folder it opens) goes too when nothing else uses it.</summary>
    public static void Delete(JsonObject root, JsonArray container, string keyId)
    {
        var i = IndexOf(container, keyId);
        if (i < 0) throw new EditException("edit.not-found", $"key '{keyId}' is not on this page");
        container.RemoveAt(i);
        DropUnused(root, [keyId]); // a folder key takes its folder (and the keys only that folder had) with it
    }

    /// <summary>Swaps the key with <paramref name="toKeyId"/>, or moves it to the end (an empty cell) when null.</summary>
    public static void Move(JsonArray container, string keyId, string? toKeyId)
    {
        var from = IndexOf(container, keyId);
        if (from < 0) throw new EditException("edit.cannot-move", $"key '{keyId}' cannot move (it comes from OBS scenes)");
        if (toKeyId == keyId) return;
        if (toKeyId == null)
        {
            var node = container[from];
            container.RemoveAt(from);
            container.Add(node);
            return;
        }
        var to = IndexOf(container, toKeyId);
        if (to < 0) throw new EditException("edit.cannot-move", $"key '{toKeyId}' cannot move (it comes from OBS scenes)");
        var a = container[from]!.DeepClone();
        var b = container[to]!.DeepClone();
        container[from] = b;
        container[to] = a;
    }

    // ---------- tabs (profiles), pages, folders (M9) ----------

    private static JsonArray Profiles(JsonObject root) => root["profiles"] as JsonArray ?? (JsonArray)(root["profiles"] = new JsonArray());

    public static JsonObject Profile(JsonObject root, string? profileId) =>
        Profiles(root).OfType<JsonObject>().FirstOrDefault(p => p["id"]?.GetValue<string>() == profileId)
        ?? throw new EditException("edit.not-found", $"tab '{profileId}'");

    /// <summary>A list in the file; when missing: a new one is added only with <paramref name="create"/> (reading leaves the file as it was).</summary>
    private static JsonArray List(JsonObject o, string name, bool create = false) =>
        o[name] as JsonArray ?? (create ? (JsonArray)(o[name] = new JsonArray()) : []);

    private static JsonObject Page(JsonObject profile, string? pageId)
    {
        var basePage = pageId?.Split('.')[0];
        return List(profile, "pages").OfType<JsonObject>().FirstOrDefault(p => p["id"]?.GetValue<string>() == basePage)
            ?? throw new EditException("edit.not-found", $"page '{pageId}'");
    }

    private static JsonObject Folder(JsonObject profile, string? folderId) =>
        List(profile, "folders").OfType<JsonObject>().FirstOrDefault(f => f["id"]?.GetValue<string>() == folderId)
        ?? throw new EditException("edit.not-found", $"folder '{folderId}'");

    private static string RandomId(string prefix, Func<string, bool> taken)
    {
        while (true)
        {
            var id = prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(3)).ToLowerInvariant();
            if (!taken(id)) return id;
        }
    }

    private static string CleanName(string? name, string what)
    {
        var n = name?.Trim() ?? "";
        if (n.Length == 0) throw new EditException("edit.invalid", $"the {what} needs a name");
        return n.Length > 40 ? n[..40] : n;
    }

    /// <summary>Moves an item of a JSON array to <paramref name="index"/> (clamped).</summary>
    private static void MoveTo(JsonArray list, JsonNode item, int index)
    {
        list.Remove(item);
        list.Insert(Math.Clamp(index, 0, list.Count), item);
    }

    /// <summary>M27: a chat tab (kind "chat"): no keys, it shows the chat.</summary>
    public static bool IsChat(JsonObject profile) => profile["kind"]?.GetValue<string>() == "chat";

    /// <param name="kind">null = a tab for keys; "chat" = the chat tab (only one; named "Chat" in every language unless a name is given).</param>
    public static string AddProfile(JsonObject root, string? name, string? icon, string? kind = null)
    {
        if (kind is not (null or "chat")) throw new EditException("edit.invalid", "kind");
        if (kind == "chat" && Profiles(root).OfType<JsonObject>().Any(IsChat)) throw new EditException("edit.chat-exists", "");
        var id = RandomId("t-", x => Profiles(root).OfType<JsonObject>().Any(p => p["id"]?.GetValue<string>() == x));
        JsonNode tabName = kind == "chat" && string.IsNullOrWhiteSpace(name)
            ? new JsonObject { ["en"] = "Chat", ["bg"] = "Чат", ["ru"] = "Чат" }
            : CleanName(name, "tab");
        var p = new JsonObject { ["id"] = id, ["name"] = tabName, ["pages"] = new JsonArray(new JsonObject { ["id"] = "p1", ["keys"] = new JsonArray() }) };
        if (!string.IsNullOrEmpty(icon)) p["icon"] = icon;
        else if (kind == "chat") p["icon"] = "chat";
        if (kind == "chat") p["kind"] = "chat";
        Profiles(root).Add(p);
        return id;
    }

    /// <summary>Name and icon: null = unchanged, "" icon = none. Index = new place among the tabs.</summary>
    public static void UpdateProfile(JsonObject root, string? profileId, string? name, string? icon, int? index)
    {
        var p = Profile(root, profileId);
        if (name != null) p["name"] = CleanName(name, "tab");
        if (icon != null) { if (icon.Length == 0) p.Remove("icon"); else p["icon"] = icon; }
        if (index != null) MoveTo(Profiles(root), p, index.Value);
    }

    /// <summary>Removes a tab with its pages and folders; keys nothing else uses go too. The last tab stays.</summary>
    public static void DeleteProfile(JsonObject root, string? profileId)
    {
        var p = Profile(root, profileId);
        if (Profiles(root).Count <= 1) throw new EditException("edit.last-one", "a deck needs at least one tab");
        var keys = KeysIn(p).ToList();
        Profiles(root).Remove(p);
        DropUnused(root, keys);
    }

    public static string AddPage(JsonObject root, string? profileId, string? name)
    {
        var p = Profile(root, profileId);
        if (IsChat(p)) throw new EditException("edit.chat-tab", "");
        var pages = List(p, "pages", create: true);
        var n = pages.Count + 1;
        while (pages.OfType<JsonObject>().Any(x => x["id"]?.GetValue<string>() == $"p{n}")) n++;
        var page = new JsonObject { ["id"] = $"p{n}", ["keys"] = new JsonArray() };
        if (!string.IsNullOrWhiteSpace(name)) page["name"] = CleanName(name, "page");
        pages.Add(page);
        return $"p{n}";
    }

    /// <summary>Name: null = unchanged, "" = no name (the deck says "Page 2"). Index = new place among the pages.</summary>
    public static void UpdatePage(JsonObject root, string? profileId, string? pageId, string? name, int? index)
    {
        var p = Profile(root, profileId);
        var page = Page(p, pageId);
        if (name != null) { if (name.Trim().Length == 0) page.Remove("name"); else page["name"] = CleanName(name, "page"); }
        if (index != null) MoveTo(List(p, "pages"), page, index.Value);
    }

    public static void DeletePage(JsonObject root, string? profileId, string? pageId)
    {
        var p = Profile(root, profileId);
        var page = Page(p, pageId);
        if (List(p, "pages").Count <= 1) throw new EditException("edit.last-one", "a tab needs at least one page");
        var keys = (page["keys"] as JsonArray ?? []).Select(RefId).OfType<string>().ToList();
        List(p, "pages").Remove(page);
        DropUnused(root, keys);
    }

    /// <summary>A new folder in the tab and a key that opens it, added to the given page/folder. Returns (folderId, keyId).</summary>
    public static (string FolderId, string KeyId) AddFolder(JsonObject root, string? profileId, JsonArray container, string? name, string? icon)
    {
        var p = Profile(root, profileId);
        var clean = CleanName(name, "folder");
        var folderId = RandomId("f-", x => List(p, "folders").OfType<JsonObject>().Any(f => f["id"]?.GetValue<string>() == x));
        List(p, "folders", create: true).Add(new JsonObject { ["id"] = folderId, ["name"] = clean, ["keys"] = new JsonArray() });
        var keyId = Add(root, container, new JsonObject { ["label"] = clean, ["icon"] = string.IsNullOrEmpty(icon) ? "folder" : icon, ["folder"] = folderId });
        return (folderId, keyId);
    }

    /// <summary>A folder key's name is also the folder's name (shown at the top while it is open).</summary>
    public static void RenameFolderOf(JsonObject root, JsonObject keyDef, string? label)
    {
        if (string.IsNullOrWhiteSpace(label) || keyDef["folder"]?.GetValue<string>() is not { } folderId) return;
        foreach (var p in Profiles(root).OfType<JsonObject>())
            foreach (var f in List(p, "folders").OfType<JsonObject>().Where(f => f["id"]?.GetValue<string>() == folderId))
                f["name"] = CleanName(label, "folder");
    }

    /// <summary>
    /// Moves a key to the end of another page or folder (any tab). A folder key can't go to another tab (the folder
    /// belongs to its tab) or into its own folder.
    /// </summary>
    public static void MoveToContainer(JsonObject root, JsonArray from, string keyId, string? toProfileId, string? toPageId, string? toFolderId, string? fromProfileId)
    {
        var i = IndexOf(from, keyId);
        if (i < 0) throw new EditException("edit.cannot-move", $"key '{keyId}' cannot move (it comes from OBS scenes)");
        var target = Container(root, toProfileId, toPageId, toFolderId);
        if (ReferenceEquals(target, from)) return;
        var folder = (Keys(root)[keyId] as JsonObject)?["folder"]?.GetValue<string>();
        if (folder != null && toProfileId != fromProfileId) throw new EditException("edit.cannot-move", "a folder stays in its own tab");
        if (folder != null && toFolderId != null && (toFolderId == folder || FolderInside(Profile(root, toProfileId), folder, toFolderId)))
            throw new EditException("edit.cannot-move", "a folder can't go inside itself");
        if (IndexOf(target, keyId) >= 0) throw new EditException("edit.cannot-move", "that page already has this key");
        var node = from[i]!;
        from.RemoveAt(i);
        // A pinned position belongs to the old page.
        target.Add(node is JsonObject o && o["key"] != null ? JsonValue.Create(o["key"]!.GetValue<string>()) : node.DeepClone());
    }

    /// <summary>True when folder <paramref name="inner"/> is somewhere inside folder <paramref name="outer"/>.</summary>
    private static bool FolderInside(JsonObject profile, string outer, string inner, int depth = 0)
    {
        if (depth > 8) return false;
        var f = List(profile, "folders").OfType<JsonObject>().FirstOrDefault(x => x["id"]?.GetValue<string>() == outer);
        if (f == null) return false;
        return (f["keys"] as JsonArray ?? []).Select(RefId).OfType<string>()
            .Select(k => (string?)((f.Root as JsonObject)?["keys"]?[k]?["folder"]?.GetValue<string>()))
            .Any(sub => sub != null && (sub == inner || FolderInside(profile, sub, inner, depth + 1)));
    }

    private static IEnumerable<string> KeysIn(JsonObject profile) =>
        List(profile, "pages").Concat(List(profile, "folders")).OfType<JsonObject>()
            .SelectMany(c => (c["keys"] as JsonArray ?? []).Select(RefId)).OfType<string>();

    /// <summary>Removes key definitions no page or folder uses any more, and folders no key opens any more (and so on).</summary>
    private static void DropUnused(JsonObject root, IEnumerable<string> candidates)
    {
        var queue = new Queue<string>(candidates.Distinct());
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (AllContainers(root).Any(c => IndexOf(c, id) >= 0)) continue;
            if (Keys(root)[id] is not JsonObject def) continue;
            Keys(root).Remove(id);
            if (def["folder"]?.GetValue<string>() is not { } folderId) continue;
            var stillOpened = Keys(root).Any(k => (k.Value as JsonObject)?["folder"]?.GetValue<string>() == folderId);
            if (stillOpened) continue;
            foreach (var p in Profiles(root).OfType<JsonObject>())
            {
                var folders = List(p, "folders");
                foreach (var f in folders.OfType<JsonObject>().Where(f => f["id"]?.GetValue<string>() == folderId).ToList())
                {
                    folders.Remove(f);
                    foreach (var k in (f["keys"] as JsonArray ?? []).Select(RefId).OfType<string>()) queue.Enqueue(k);
                }
            }
        }
    }

    private static int IndexOf(JsonArray container, string keyId)
    {
        for (var i = 0; i < container.Count; i++)
            if (RefId(container[i]) == keyId) return i;
        return -1;
    }

    /// <summary>Every page and folder key list.</summary>
    public static IEnumerable<JsonArray> Containers(JsonObject root) => AllContainers(root);

    /// <summary>Takes the key off every page and folder and drops its definition (M12b: a scene key switched off).</summary>
    public static bool RemoveEverywhere(JsonObject root, string keyId)
    {
        var removed = false;
        foreach (var c in AllContainers(root).ToList())
            for (int i; (i = IndexOf(c, keyId)) >= 0;) { c.RemoveAt(i); removed = true; }
        DropUnused(root, [keyId]);
        return removed;
    }

    /// <summary>On some page or in some folder.</summary>
    public static bool IsPlaced(JsonObject root, string keyId) => AllContainers(root).Any(c => IndexOf(c, keyId) >= 0);

    private static IEnumerable<JsonArray> AllContainers(JsonObject root) =>
        (root["profiles"] as JsonArray ?? []).OfType<JsonObject>()
            .SelectMany(p => (p["pages"] as JsonArray ?? []).Concat(p["folders"] as JsonArray ?? []))
            .OfType<JsonObject>().Select(c => c["keys"]).OfType<JsonArray>();

    /// <summary>
    /// What the editor may change on a key. <c>simple</c> = one plain action (fully editable); <c>template</c>,
    /// <c>recipe</c>, <c>folder</c> = only label/icon/colours; <c>generated</c> = made from OBS scenes, read-only.
    /// </summary>
    /// <summary>
    /// M12: a plain <c>{ "template": "go-live" }</c> key (no params, nothing else run) whose recipe an action replaces:
    /// the editors show it as that action with its settings; saving the form turns it into that action.
    /// </summary>
    public static JsonObject? ReplacedTemplate(JsonObject def, ManifestCatalog catalog) =>
        def["template"]?.GetValue<string>() is { } t && def["params"] == null && def["actions"] == null && def["on"] == null && def["off"] == null && def["longPress"] == null
            ? catalog.ForTemplate(t) : null;

    public static string Kind(JsonObject? def, ManifestCatalog catalog)
    {
        if (def == null) return "generated";
        if (def["folder"] != null) return "folder";
        if (def["template"] != null) return ReplacedTemplate(def, catalog) != null ? "simple" : "template";
        if (def["on"] != null || def["off"] != null) return "recipe";
        if (def["actions"] is not JsonArray a || a.Count == 0) return def["longPress"] != null ? "recipe" : "simple";
        if (a.Count != 1 || a[0] is not JsonObject s || s["do"]?.GetValue<string>() is not { } d || catalog.Get(d) is not { } m) return "recipe";
        // A long press the action itself suggests (timer: hold = reset) keeps the key simple.
        if (def["longPress"] is JsonNode lp && !JsonNode.DeepEquals(lp, SuggestedLongPress(m, s))) return "recipe";
        return "simple";
    }

    /// <summary>
    /// Applies the form to a key definition. <paramref name="current"/> is what the form showed (resolved,
    /// localized): a field the person did not change keeps its original (maybe multi-language) value.
    /// </summary>
    public static void Apply(JsonObject def, EditKey form, ResolvedKey? current, string? locale, ManifestCatalog catalog)
    {
        var kind = Kind(def, catalog);
        if (kind == "generated") throw new EditException("edit.read-only", "keys made from OBS scenes change in OBS");

        if (form.Label != null && form.Label != LayoutBuilder.Localize(current?.Label, locale))
        {
            if (form.Label.Length == 0) def.Remove("label");
            else def["label"] = form.Label;
        }
        if (form.ShortLabel != null && form.ShortLabel != LayoutBuilder.Localize(current?.ShortLabel, locale))
        {
            if (form.ShortLabel.Trim().Length == 0) def.Remove("shortLabel");
            else def["shortLabel"] = form.ShortLabel.Trim() is { Length: > 40 } t ? t[..40] : form.ShortLabel.Trim();
        }
        if (form.Icon != null && form.Icon != current?.Icon)
        {
            if (form.Icon.Length == 0) def.Remove("icon");
            else def["icon"] = form.Icon;
        }

        if (form.Color != null || form.OnColor != null)
        {
            // A key's "looks" replaces its template's looks as a whole: start from what is in effect now.
            var looks = def["looks"] as JsonObject ?? (current?.Looks?.DeepClone() as JsonObject) ?? new JsonObject();
            def["looks"] = looks;
            SetColor(looks, "off", form.Color);
            SetColor(looks, "on", form.OnColor);
            if (looks.Count == 0) def.Remove("looks");
        }

        var action = form.Action;
        if (form.ClearAction == true)
        {
            // M13: a label-only key. A ready-made key keeps how it looked.
            if (kind == "folder") throw new EditException("edit.read-only", "a folder key opens its folder");
            MakeOwn(def, current, keepBehaviour: false);
            foreach (var f in new[] { "actions", "on", "off", "longPress", "state", "dynamic", "params" }) def.Remove(f);
            return;
        }
        if (form.Steps != null)
        {
            if (!StepsEditable(def, current, catalog)) throw new EditException("edit.read-only", "this key's steps can only be changed in the layout file on the PC");
            var steps = CleanSteps(form.Steps, current, catalog);
            if (steps.Count == 0) { Apply(def, new EditKey(ClearAction: true), current, locale, catalog); return; }
            if (steps.Count == 1 && catalog.Get(steps[0]!["do"]!.GetValue<string>()) != null)
                action = (JsonObject)steps[0]!; // one plain action: an ordinary key again (its own state, tile, long press)
            else
            {
                MakeOwn(def, current, keepBehaviour: true);
                def["actions"] = steps;
                return;
            }
        }

        if (action != null)
        {
            if (kind != "simple" && form.Steps == null) throw new EditException("edit.read-only", "this key runs several steps; change them in the layout file on the PC");
            // An old ready-made key becomes the action: keep what it looked like (name, icon, looks) in the key itself.
            MakeOwn(def, current, keepBehaviour: false);
            var id = action["do"]?.GetValue<string>();
            var manifest = id != null ? catalog.Get(id) : null;
            if (manifest == null) throw new EditException("plugin.unknown", $"'{id}'");
            var step = CleanStep(manifest, action, keepCommon: false);
            def["actions"] = new JsonArray(step);
            var state = SuggestedState(manifest, step);
            if (state != null) def["state"] = state;
            else def.Remove("state");
            if (SuggestedDynamic(manifest, step) is { } dyn) def["dynamic"] = dyn;
            else def.Remove("dynamic");
            if (SuggestedLongPress(manifest, step) is { } lp) def["longPress"] = lp;
            else def.Remove("longPress");
            // A timer at 0 should turn red even when the person picked no "on" colour.
            if (state != null && form.OnColor == null && manifest["suggestedOnColor"]?.GetValue<string>() is { } onColor &&
                (def["looks"] as JsonObject ?? current?.Looks)?["on"]?["color"] == null)
            {
                var looks = def["looks"] as JsonObject ?? (current?.Looks?.DeepClone() as JsonObject) ?? new JsonObject();
                def["looks"] = looks;
                SetColor(looks, "on", onColor);
            }
            // M32: a key that can wait ("paused", e.g. Game push-to-talk while the game is not in front) gets its colour.
            if (state != null && manifest["suggestedPausedColor"]?.GetValue<string>() is { } pausedColor &&
                (def["looks"] as JsonObject ?? current?.Looks)?["paused"]?["color"] == null)
            {
                var looks = def["looks"] as JsonObject ?? (current?.Looks?.DeepClone() as JsonObject) ?? new JsonObject();
                def["looks"] = looks;
                SetColor(looks, "paused", pausedColor);
            }
        }
    }

    /// <summary>
    /// A ready-made (template) key becomes the key's own: what it looked like (and with <paramref name="keepBehaviour"/>
    /// its state, live value and long press) goes into the key itself.
    /// </summary>
    private static void MakeOwn(JsonObject def, ResolvedKey? current, bool keepBehaviour)
    {
        if (def["template"] == null) return;
        if (def["label"] == null && current?.Label != null) def["label"] = current.Label.DeepClone();
        if (def["shortLabel"] == null && current?.ShortLabel != null) def["shortLabel"] = current.ShortLabel.DeepClone();
        if (def["icon"] == null && current?.Icon != null) def["icon"] = current.Icon;
        if (def["looks"] == null && current?.Looks != null) def["looks"] = current.Looks.DeepClone();
        if (keepBehaviour)
        {
            if (def["state"] == null && current?.State != null) def["state"] = current.State;
            if (def["longPress"] == null && current?.LongPress != null) def["longPress"] = current.LongPress.DeepClone();
            if (def["dynamic"] == null && current?.Dynamic != null) def["dynamic"] = current.Dynamic.DeepClone();
        }
        def.Remove("template");
        def.Remove("params");
    }

    /// <summary>
    /// M13: a key's steps can be edited in a form when it runs one plain list of steps: not on/off branches, not a
    /// folder, not an M12 action key that stands for a recipe (that one has its own settings).
    /// </summary>
    public static bool StepsEditable(JsonObject? def, ResolvedKey? current, ManifestCatalog catalog)
    {
        var kind = Kind(def, catalog);
        if (def == null || kind is "generated" or "folder") return false;
        if (def["template"] != null && ReplacedTemplate(def, catalog) != null) return false;
        // A ready-made key: its recipe decides. Otherwise the file does (the loaded layout may lag a just-saved change).
        return def["template"] != null ? current?.On == null && current?.Off == null : def["on"] == null && def["off"] == null;
    }

    /// <summary>The step list a form shows: a ready-made key's steps as they run, otherwise the key's own.</summary>
    public static JsonArray StepsOf(JsonObject def, ResolvedKey? current) =>
        (def["template"] != null ? current?.Actions : def["actions"] as JsonArray)?.DeepClone() as JsonArray ?? new JsonArray();

    /// <summary>Fields any step may carry (docs/recipes.md §4).</summary>
    private static readonly string[] CommonStepFields = ["name", "timeoutMs", "continueOnError"];

    /// <summary>One action step with only what its manifest knows (plus the common step fields when asked).</summary>
    private static JsonObject CleanStep(JsonObject manifest, JsonObject given, bool keepCommon)
    {
        var step = new JsonObject { ["do"] = manifest["id"]!.GetValue<string>() };
        var props = manifest["params"]?["properties"] as JsonObject ?? [];
        foreach (var (name, value) in given)
        {
            if (name == "do" || value == null) continue;
            if (!props.ContainsKey(name) && !(keepCommon && CommonStepFields.Contains(name))) continue; // only what the manifest knows
            if (value is JsonValue v && v.TryGetValue<string>(out var s) && s.Length == 0) continue;
            step[name] = value.DeepClone();
        }
        foreach (var req in (manifest["params"]?["required"] as JsonArray ?? []).Select(r => r!.GetValue<string>()))
            if (step[req] == null && props[req]?["default"] == null)
                throw new EditException("params.invalid", $"'{req}' is required");
        return step;
    }

    public const int MaxSteps = 30;

    /// <summary>
    /// The steps a form sent: actions from the catalog (cleaned like a one-action key), "wait" (ms), and other flow
    /// steps (if, remember, recipe…) only when they are one of the key's own steps, unchanged: a form can keep, move
    /// or remove those, not make new ones.
    /// </summary>
    public static JsonArray CleanSteps(JsonArray given, ResolvedKey? current, ManifestCatalog catalog)
    {
        if (given.Count > MaxSteps) throw new EditException("edit.invalid", $"at most {MaxSteps} steps");
        var own = (current?.Actions ?? []).OfType<JsonObject>().ToList();
        var steps = new JsonArray();
        foreach (var n in given)
        {
            if (n is not JsonObject s || s["do"]?.GetValue<string>() is not { Length: > 0 } d) throw new EditException("edit.invalid", "a step without an action");
            if (d == "wait")
            {
                var ms = s["ms"] is JsonValue v && v.TryGetValue<double>(out var x) ? (long)x : -1;
                if (ms is < 0 or > 3_600_000) throw new EditException("params.invalid", "'ms' must be 0 to 3600000");
                var w = new JsonObject { ["do"] = "wait", ["ms"] = ms };
                if (s["name"] is JsonValue nm && nm.TryGetValue<string>(out var name) && name.Length > 0) w["name"] = name;
                steps.Add(w);
            }
            else if (catalog.Get(d) is { } m) steps.Add(CleanStep(m, s, keepCommon: true));
            else if (own.Any(o => JsonNode.DeepEquals(o, s))) steps.Add(s.DeepClone());
            else throw new EditException("edit.read-only", $"the step '{d}' can only be kept, moved or removed here");
        }
        return steps;
    }

    private static void SetColor(JsonObject looks, string look, string? color)
    {
        if (color == null) return;
        var o = looks[look] as JsonObject;
        if (color is "" or "neutral")
        {
            o?.Remove("color");
            if (o is { Count: 0 }) looks.Remove(look);
            return;
        }
        if (o == null) looks[look] = o = new JsonObject();
        o["color"] = color;
    }

    /// <summary>The manifest's suggestedState with $params filled from the step (defaults when missing).</summary>
    public static string? SuggestedState(JsonObject manifest, JsonObject step) =>
        manifest["suggestedState"]?.GetValue<string>() is { } template ? Fill(template, manifest, step) : null;

    /// <summary>The manifest's suggestedDynamic (tile value, live label…) with $params filled; null when there is none.</summary>
    public static JsonObject? SuggestedDynamic(JsonObject manifest, JsonObject step)
    {
        if (manifest["suggestedDynamic"] is not JsonObject templates) return null;
        var o = new JsonObject();
        foreach (var (field, t) in templates)
            if (t?.GetValue<string>() is { } template && Fill(template, manifest, step) is { } text) o[field] = text;
        return o.Count > 0 ? o : null;
    }

    /// <summary>The same step with the manifest's suggestedLongPress parameters on top (timer: hold = reset).</summary>
    public static JsonArray? SuggestedLongPress(JsonObject manifest, JsonObject step)
    {
        if (manifest["suggestedLongPress"] is not JsonObject overrides) return null;
        var s = (JsonObject)step.DeepClone();
        foreach (var (name, value) in overrides) s[name] = value?.DeepClone();
        return new JsonArray(s);
    }

    private static string? Fill(string template, JsonObject manifest, JsonObject step)
    {
        var props = manifest["params"]?["properties"] as JsonObject ?? [];
        foreach (var (name, p) in props.OrderByDescending(p => p.Key.Length))
        {
            var value = step[name] ?? p?["default"];
            var text = value is JsonValue v && v.TryGetValue<string>(out var s) ? s : value?.ToJsonString();
            if (template.Contains("$" + name) && text == null) return null;
            template = template.Replace("$" + name, text?.Replace("'", ""));
        }
        return template;
    }
}
