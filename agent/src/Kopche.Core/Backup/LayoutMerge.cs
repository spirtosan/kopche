using System.Text.Json.Nodes;
using Kopche.Core.Actions;

namespace Kopche.Core.Backup;

/// <summary>
/// M21 Import → "Add to mine": takes ticked tabs and keys from a settings file and adds them to this PC's layout.
/// Nothing of mine is changed or removed. A tab whose name I already have comes in as "Name (2)"; a key id or tab id
/// that is taken gets a new one; the recipes those keys use come along (a recipe with the same name but other steps is
/// renamed "name-2"). Keys made from OBS's scene list are left out (they belong to that PC's OBS).
/// </summary>
public static class LayoutMerge
{
    /// <summary>One tab of the file, as offered for ticking.</summary>
    public sealed record TabInfo(string Id, string Name, string? Icon, IReadOnlyList<KeyInfo> Keys);

    /// <summary>One key of a tab's pages (a folder key brings its folder's keys along).</summary>
    public sealed record KeyInfo(string Id, string Label, string? Icon, int FolderKeys);

    /// <summary>What to take: tab id → the key ids to take from its pages (an empty list = the tab with no keys).</summary>
    public sealed record Selection(IReadOnlyDictionary<string, IReadOnlyCollection<string>> Tabs);

    public sealed record Result(JsonObject Layout, JsonObject? NewRecipes, IReadOnlyList<string> AddedTabs, int AddedKeys);

    /// <summary>The tabs and keys of <paramref name="theirs"/> for the "Add to mine" list, names in <paramref name="locale"/>.</summary>
    public static IReadOnlyList<TabInfo> Offer(JsonObject theirs, IReadOnlyDictionary<string, JsonObject> theirRecipes, string? locale)
    {
        var keys = theirs["keys"] as JsonObject ?? [];
        var list = new List<TabInfo>();
        foreach (var p in (theirs["profiles"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var folders = (p["folders"] as JsonArray ?? []).OfType<JsonObject>().ToDictionary(f => Str(f["id"]) ?? "", f => f);
            var tabKeys = new List<KeyInfo>();
            foreach (var id in PageKeyIds(p))
            {
                if (keys[id] is not JsonObject k) continue;
                var folderKeys = Str(k["folder"]) is { } fid && folders.TryGetValue(fid, out var f) ? KeyIds(f["keys"]).Count() : 0;
                tabKeys.Add(new KeyInfo(id, KeyLabel(k, theirRecipes, locale) ?? id, Str(k["icon"]) ?? Str(Template(k, theirRecipes)?["icon"]), folderKeys));
            }
            list.Add(new TabInfo(Str(p["id"]) ?? "", Text(p["name"], locale) ?? Str(p["id"]) ?? "?", Str(p["icon"]), tabKeys));
        }
        return list;
    }

    public static Result Merge(JsonObject mine, IReadOnlyDictionary<string, JsonObject> myRecipes,
        JsonObject theirs, IReadOnlyDictionary<string, JsonObject> theirRecipes, Selection selection, string? locale)
    {
        var result = (JsonObject)mine.DeepClone();
        var myProfiles = result["profiles"] as JsonArray ?? (JsonArray)(result["profiles"] = new JsonArray());
        var myKeys = result["keys"] as JsonObject ?? (JsonObject)(result["keys"] = new JsonObject());
        var theirKeys = theirs["keys"] as JsonObject ?? [];

        var takenNames = new HashSet<string>(myProfiles.OfType<JsonObject>().SelectMany(p => AllTexts(p["name"])), StringComparer.OrdinalIgnoreCase);
        var takenProfileIds = new HashSet<string>(myProfiles.OfType<JsonObject>().Select(p => Str(p["id"]) ?? ""), StringComparer.Ordinal);
        var keyIdMap = new Dictionary<string, string>(StringComparer.Ordinal);   // their key id → id in my file
        var neededRecipes = new HashSet<string>(StringComparer.Ordinal);
        var addedTabs = new List<string>();
        var addedKeys = 0;

        foreach (var p in (theirs["profiles"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var pid = Str(p["id"]) ?? "";
            if (!selection.Tabs.TryGetValue(pid, out var wanted)) continue;
            var tab = new JsonObject();
            // Id: theirs, or a new one when I have it already.
            var newId = pid;
            for (var n = 2; takenProfileIds.Contains(newId) || newId.Length == 0; n++) newId = $"{(pid.Length > 0 ? pid : "tab")}-{n}";
            takenProfileIds.Add(newId);
            tab["id"] = newId;
            tab["name"] = FreeName(p["name"], takenNames, locale);
            foreach (var t in AllTexts(tab["name"])) takenNames.Add(t);
            if (p["icon"] != null) tab["icon"] = p["icon"]!.DeepClone();
            // autoSwitch is not carried: "this app opens that tab" would now fight with my own tabs.

            var folders = (p["folders"] as JsonArray ?? []).OfType<JsonObject>().ToDictionary(f => Str(f["id"]) ?? "", f => f);
            var takenFolders = new List<JsonObject>();
            string? Take(string theirId)
            {
                if (keyIdMap.TryGetValue(theirId, out var already)) return already;
                if (theirKeys[theirId] is not JsonObject def) return null;
                var id = theirId;
                for (var n = 2; myKeys.ContainsKey(id); n++) id = $"{theirId}-{n}";
                keyIdMap[theirId] = id;
                myKeys[id] = def.DeepClone();
                addedKeys++;
                foreach (var r in RecipesOf(def)) neededRecipes.Add(r);
                if (Str(def["folder"]) is { } fid && folders.TryGetValue(fid, out var folder))
                {
                    var copy = new JsonObject { ["id"] = fid };
                    if (folder["name"] != null) copy["name"] = folder["name"]!.DeepClone();
                    copy["keys"] = new JsonArray(KeyRefs(folder["keys"], Take).ToArray());
                    takenFolders.Add(copy);
                }
                return id;
            }

            var pages = new JsonArray();
            foreach (var page in (p["pages"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var np = new JsonObject { ["id"] = page["id"]?.DeepClone() };
                if (page["name"] != null) np["name"] = page["name"]!.DeepClone();
                np["keys"] = new JsonArray(KeyRefs(page["keys"], id => wanted.Contains(id) ? Take(id) : null).ToArray());
                pages.Add(np);
            }
            if (pages.Count == 0) pages.Add(new JsonObject { ["id"] = "p1", ["keys"] = new JsonArray() });
            tab["pages"] = pages;
            if (takenFolders.Count > 0) tab["folders"] = new JsonArray(takenFolders.ToArray());
            myProfiles.Add(tab);
            addedTabs.Add(Text(tab["name"], locale) ?? newId);
        }

        // Recipes the taken keys use, and the ones those use in turn.
        var newRecipes = new JsonObject();
        var recipeNameMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var queue = new Queue<string>(neededRecipes);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var allMine = new HashSet<string>(myRecipes.Keys, StringComparer.Ordinal);
        while (queue.Count > 0)
        {
            var name = queue.Dequeue();
            if (!seen.Add(name) || !theirRecipes.TryGetValue(name, out var def)) continue;
            foreach (var r in RecipesOf(def)) queue.Enqueue(r);
            if (myRecipes.TryGetValue(name, out var same) && JsonNode.DeepEquals(same, def)) continue; // I have it already
            var newName = name;
            for (var n = 2; allMine.Contains(newName); n++) newName = $"{name}-{n}";
            allMine.Add(newName);
            recipeNameMap[name] = newName;
            newRecipes[newName] = def.DeepClone();
        }
        if (recipeNameMap.Any(m => m.Key != m.Value))
        {
            foreach (var id in keyIdMap.Values) Rename(myKeys[id], recipeNameMap);
            foreach (var (_, def) in newRecipes) Rename(def, recipeNameMap);
        }
        return new Result(result, newRecipes.Count > 0 ? new JsonObject { ["recipes"] = newRecipes } : null, addedTabs, addedKeys);
    }

    // ---------- helpers ----------

    private static IEnumerable<JsonNode> KeyRefs(JsonNode? refs, Func<string, string?> take)
    {
        foreach (var r in refs as JsonArray ?? [])
        {
            switch (r)
            {
                case JsonValue v when v.TryGetValue<string>(out var id):
                    if (take(id) is { } nid) yield return JsonValue.Create(nid);
                    break;
                case JsonObject o when Str(o["key"]) is { } kid:
                    if (take(kid) is { } nid2)
                    {
                        var copy = (JsonObject)o.DeepClone();
                        copy["key"] = nid2;
                        yield return copy;
                    }
                    break;
                // { "generate": … } (OBS scene keys) is left out on purpose.
            }
        }
    }

    private static IEnumerable<string> PageKeyIds(JsonObject profile) =>
        (profile["pages"] as JsonArray ?? []).OfType<JsonObject>().SelectMany(pg => KeyIds(pg["keys"])).Distinct();

    private static IEnumerable<string> KeyIds(JsonNode? refs) =>
        (refs as JsonArray ?? []).Select(r => r switch
        {
            JsonValue v when v.TryGetValue<string>(out var id) => id,
            JsonObject o => Str(o["key"]),
            _ => null,
        }).OfType<string>();

    /// <summary>Names of the recipes a key or recipe uses (its template, and "recipe" steps at any depth).</summary>
    private static IEnumerable<string> RecipesOf(JsonNode? node)
    {
        var found = new List<string>();
        void Walk(JsonNode? n)
        {
            switch (n)
            {
                case JsonObject o:
                    if (Str(o["template"]) is { } t) found.Add(t);
                    if (Str(o["do"]) == "recipe" && Str(o["name"]) is { } r) found.Add(r);
                    foreach (var (_, v) in o) Walk(v);
                    break;
                case JsonArray a:
                    foreach (var v in a) Walk(v);
                    break;
            }
        }
        Walk(node);
        return found;
    }

    private static void Rename(JsonNode? node, IReadOnlyDictionary<string, string> map)
    {
        switch (node)
        {
            case JsonObject o:
                if (Str(o["template"]) is { } t && map.TryGetValue(t, out var nt)) o["template"] = nt;
                if (Str(o["do"]) == "recipe" && Str(o["name"]) is { } r && map.TryGetValue(r, out var nr)) o["name"] = nr;
                foreach (var (_, v) in o.ToList()) Rename(v, map);
                break;
            case JsonArray a:
                foreach (var v in a) Rename(v, map);
                break;
        }
    }

    /// <summary>The name, or "Name (2)", "Name (3)"… when I have a tab called that (in any language).</summary>
    private static JsonNode? FreeName(JsonNode? name, HashSet<string> taken, string? locale)
    {
        if (!AllTexts(name).Any(taken.Contains)) return name?.DeepClone();
        for (var n = 2; ; n++)
        {
            var suffix = $" ({n})";
            var candidate = name switch
            {
                JsonObject o => (JsonNode)new JsonObject(o.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)JsonValue.Create(Str(kv.Value) + suffix)))),
                _ => JsonValue.Create((Str(name) ?? "Tab") + suffix),
            };
            if (!AllTexts(candidate).Any(taken.Contains)) return candidate;
        }
    }

    private static IEnumerable<string> AllTexts(JsonNode? name) => name switch
    {
        JsonObject o => o.Select(kv => Str(kv.Value)).OfType<string>(),
        _ when Str(name) is { } s => [s],
        _ => [],
    };

    private static string? Text(JsonNode? node, string? locale) => node switch
    {
        JsonObject o => Str(o[Lang.Code(locale)]) ?? Str(o["en"]) ?? o.Select(kv => Str(kv.Value)).FirstOrDefault(s => s != null),
        _ => Str(node),
    };

    private static JsonObject? Template(JsonObject key, IReadOnlyDictionary<string, JsonObject> recipes) =>
        Str(key["template"]) is { } t && recipes.TryGetValue(t, out var r) ? r : null;

    private static string? KeyLabel(JsonObject key, IReadOnlyDictionary<string, JsonObject> recipes, string? locale)
    {
        var label = Text(key["label"], locale) ?? Text(Template(key, recipes)?["label"], locale);
        if (label == null) return null;
        // A template's label may use its params ("$app"): fill them in for the list.
        if (key["params"] is JsonObject ps)
            foreach (var (k, v) in ps) label = label.Replace("$" + k, Str(v) ?? "");
        return label;
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
