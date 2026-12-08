using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Protocol;

namespace Kopche.Core.Layout;

/// <summary>A key after template merge and $param substitution. Still JSON for the parts the deck never sees.</summary>
public sealed record ResolvedKey(
    string Id,
    JsonNode? Label,
    string? Icon,
    JsonObject? Looks,
    string? State,
    JsonArray? Actions,
    JsonArray? On,
    JsonArray? Off,
    JsonArray? LongPress,
    string? Folder,
    JsonObject? Dynamic = null,
    /// <summary>M33: shown on the key instead of the label (maybe multi-language); null = the label.</summary>
    JsonNode? ShortLabel = null);

/// <summary>Layout + recipe files loaded from the config folder (docs/recipes.md).</summary>
public sealed class LayoutConfig
{
    public required string Name { get; init; }
    public required JsonArray Profiles { get; init; }
    public required IReadOnlyDictionary<string, ResolvedKey> Keys { get; init; }
    public Pos BackPos { get; init; } = new(0, 0);
    public JsonObject? Placements { get; init; }
    /// <summary>Named recipes/templates from recipes/*.json (for nested <c>recipe</c> steps).</summary>
    public IReadOnlyDictionary<string, JsonObject> Recipes { get; init; } = new Dictionary<string, JsonObject>();

    private static readonly JsonDocumentOptions DocOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static LayoutConfig Load(string configDir, string layoutName = "default", IEnumerable<IKeyGenerator>? generators = null)
    {
        var recipes = new Dictionary<string, JsonObject>();
        var recipesDir = Path.Combine(configDir, "recipes");
        if (Directory.Exists(recipesDir))
        {
            foreach (var f in Directory.EnumerateFiles(recipesDir, "*.json").Where(f => !Config.ConfigRescue.IsBroken(f)).Order())
            {
                var root = Parse(f);
                if (root["recipes"] is JsonObject rs)
                    foreach (var (name, def) in rs)
                        if (def is JsonObject o) recipes[name] = o;
            }
        }
        var layoutFile = Path.Combine(configDir, "layouts", layoutName + ".json");
        return FromJson(Parse(layoutFile), recipes, generators);
    }

    private static JsonObject Parse(string file) =>
        JsonNode.Parse(File.ReadAllText(file), documentOptions: DocOptions) as JsonObject
        ?? throw new InvalidDataException($"{file}: root must be an object");

    public static LayoutConfig FromJson(JsonObject layout, IReadOnlyDictionary<string, JsonObject> recipes, IEnumerable<IKeyGenerator>? generators = null)
    {
        var keys = new Dictionary<string, ResolvedKey>();
        var keyDefs = (layout["keys"] as JsonObject)?.DeepClone() as JsonObject ?? [];
        var profiles = ExpandGenerated(
            layout["profiles"] as JsonArray ?? throw new InvalidDataException("layout: 'profiles' missing"), keyDefs, generators);
        foreach (var (id, def) in keyDefs)
        {
            if (def is not JsonObject k) continue;
            keys[id] = Resolve(id, k, recipes);
        }
        var back = layout["backPos"] is JsonArray bp ? new Pos(bp[0]!.GetValue<int>(), bp[1]!.GetValue<int>()) : new Pos(0, 0);
        return new LayoutConfig
        {
            Name = layout["name"]?.GetValue<string>() ?? "default",
            Profiles = profiles,
            Keys = keys,
            BackPos = back,
            Placements = layout["placements"] as JsonObject,
            Recipes = recipes,
        };
    }

    /// <summary>
    /// Replaces <c>{ "generate": name, "template"?: t }</c> page/folder entries with the generators' keys and adds their
    /// definitions to <paramref name="keyDefs"/>. Unknown generator names expand to nothing (the config check reports them).
    /// </summary>
    internal static JsonArray ExpandGenerated(JsonArray profiles, JsonObject keyDefs, IEnumerable<IKeyGenerator>? generators)
    {
        var byName = (generators ?? []).ToDictionary(g => g.Name, StringComparer.Ordinal);
        var result = (JsonArray)profiles.DeepClone();
        foreach (var p in result.OfType<JsonObject>())
            foreach (var container in (p["pages"] as JsonArray ?? []).Concat(p["folders"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (container["keys"] is not JsonArray refs) continue;
                var expanded = new JsonArray();
                foreach (var r in refs)
                {
                    if (r is JsonObject o && o["generate"]?.GetValue<string>() is { } name)
                    {
                        if (!byName.TryGetValue(name, out var gen)) continue;
                        foreach (var k in gen.Keys(o["template"]?.GetValue<string>()))
                        {
                            if (!keyDefs.ContainsKey(k.Id)) keyDefs[k.Id] = k.Def.DeepClone();
                            expanded.Add(k.Id);
                        }
                    }
                    else expanded.Add(r?.DeepClone());
                }
                container["keys"] = expanded;
            }
        return result;
    }

    private static ResolvedKey Resolve(string id, JsonObject key, IReadOnlyDictionary<string, JsonObject> recipes)
    {
        var merged = new JsonObject();
        var templateName = key["template"]?.GetValue<string>();
        if (templateName != null)
        {
            if (!recipes.TryGetValue(templateName, out var template))
                throw new InvalidDataException($"key '{id}': unknown template '{templateName}'");
            foreach (var (name, value) in template) merged[name] = value?.DeepClone();
        }
        foreach (var (name, value) in key)
            if (name is not ("template" or "params")) merged[name] = value?.DeepClone();

        if (key["params"] is JsonObject ps)
        {
            var values = ps.ToDictionary(p => p.Key, p => p.Value?.ToString() ?? "");
            merged = (JsonObject)Substitute(merged, values);
        }

        return new ResolvedKey(
            id,
            merged["label"],
            merged["icon"]?.GetValue<string>(),
            merged["looks"] as JsonObject,
            merged["state"]?.GetValue<string>(),
            merged["actions"] as JsonArray,
            merged["on"] as JsonArray,
            merged["off"] as JsonArray,
            merged["longPress"] as JsonArray,
            merged["folder"]?.GetValue<string>(),
            merged["dynamic"] as JsonObject,
            merged["shortLabel"]);
    }

    /// <summary>Replaces $param placeholders in all strings. Unknown $names (recipe variables) stay as they are.</summary>
    internal static JsonNode Substitute(JsonNode node, IReadOnlyDictionary<string, string> values)
    {
        switch (node)
        {
            case JsonObject o:
                var no = new JsonObject();
                foreach (var (k, v) in o) no[k] = v == null ? null : Substitute(v, values);
                return no;
            case JsonArray a:
                var na = new JsonArray();
                foreach (var v in a) na.Add(v == null ? null : Substitute(v, values));
                return na;
            case JsonValue v when v.TryGetValue<string>(out var s) && s.Contains('$'):
                foreach (var (name, value) in values.OrderByDescending(p => p.Key.Length))
                    s = s.Replace("$" + name, value);
                return JsonValue.Create(s);
            default:
                return node.DeepClone();
        }
    }
}

/// <summary>Builds the render-ready <see cref="LayoutMessage"/> for one device (grid, orientation, locale).</summary>
public static class LayoutBuilder
{
    /// <summary>M27: tabs a deck may show at the top (it shows as many of them as fit its width; an upright phone 3).</summary>
    public const int MaxShown = 6;

    public static LayoutMessage Build(LayoutConfig cfg, Grid grid, string orientation, string? locale, int rev, string? deviceId = null, IReadOnlyList<string>? profilesShown = null)
    {
        var profiles = new List<LayoutProfile>();
        foreach (var pNode in cfg.Profiles)
        {
            if (pNode is not JsonObject p) continue;
            var pid = p["id"]!.GetValue<string>();
            var pages = new List<LayoutPage>();
            foreach (var pageNode in p["pages"] as JsonArray ?? [])
            {
                if (pageNode is not JsonObject page) continue;
                var pageId = page["id"]!.GetValue<string>();
                var placements = deviceId != null ? cfg.Placements?[deviceId]?[pageId] as JsonObject : null;
                var chunks = Place(cfg, page["keys"] as JsonArray, grid, reserved: null, placements, locale);
                if (chunks.Count == 0) chunks.Add([]); // an empty page still shows (a new page waiting for keys)
                for (var i = 0; i < chunks.Count; i++)
                    pages.Add(new LayoutPage(i == 0 ? pageId : $"{pageId}.{i + 1}", chunks[i], Localize(page["name"], locale)));
            }
            var folders = new List<LayoutFolder>();
            foreach (var fNode in p["folders"] as JsonArray ?? [])
            {
                if (fNode is not JsonObject f) continue;
                var back = new LayoutKey { Id = "back", Pos = cfg.BackPos, Icon = "arrow_back", IsBack = true };
                var chunks = Place(cfg, f["keys"] as JsonArray, grid, reserved: cfg.BackPos, null, locale);
                // Folders are a single page in v1; extra keys beyond the grid are dropped (config check warns).
                folders.Add(new LayoutFolder(f["id"]!.GetValue<string>(), [back, .. chunks.FirstOrDefault() ?? []], Localize(f["name"], locale)));
            }
            if (pages.Count == 0) pages.Add(new LayoutPage("p1", []));
            profiles.Add(new LayoutProfile(pid, Localize(p["name"], locale) ?? pid, pages, folders.Count > 0 ? folders : null, p["icon"]?.GetValue<string>(),
                p["kind"]?.GetValue<string>() == "chat" ? "chat" : null));
        }
        if (profiles.Count == 0) throw new InvalidDataException("layout has no profiles");
        // Unknown ids (a profile removed from the config) are dropped; nothing left = default (the first ones that fit).
        var shown = profilesShown?.Where(id => profiles.Any(p => p.Id == id)).Distinct().Take(MaxShown).ToList();
        if (shown is { Count: 0 }) shown = null;
        shown = shown?.OrderBy(id => profiles.FindIndex(p => p.Id == id)).ToList();
        var first = shown != null ? profiles.First(p => p.Id == shown[0]) : profiles[0];

        return new LayoutMessage
        {
            Rev = rev,
            Grid = grid,
            Orientation = orientation,
            Profiles = profiles,
            ProfilesShown = shown,
            Active = new ActiveLocation(first.Id, first.Pages[0].Id),
            BackPos = cfg.BackPos,
        };
    }

    /// <summary>
    /// Places keys on the grid: pinned keys first, then the rest flowed left→right, top→bottom.
    /// Returns one list per page (overflow continues on extra pages).
    /// </summary>
    internal static List<List<LayoutKey>> Place(LayoutConfig cfg, JsonArray? refs, Grid grid, Pos? reserved, JsonObject? placements, string? locale)
    {
        var pages = new List<List<LayoutKey>>();
        if (refs == null || refs.Count == 0) return pages;

        var pinned = new List<(string id, Pos pos)>();
        var flowed = new List<string>();
        foreach (var r in refs)
        {
            string id; Pos? pos = null;
            if (r is JsonObject o)
            {
                id = o["key"]!.GetValue<string>();
                if (o["pos"] is JsonArray a) pos = new Pos(a[0]!.GetValue<int>(), a[1]!.GetValue<int>());
            }
            else id = r!.GetValue<string>();
            if (placements?[id] is JsonArray pa) pos = new Pos(pa[0]!.GetValue<int>(), pa[1]!.GetValue<int>());
            if (pos != null && pos.Col < grid.Cols && pos.Row < grid.Rows) pinned.Add((id, pos));
            else flowed.Add(id);
        }

        var current = new List<LayoutKey>();
        var used = new HashSet<(int, int)>();
        if (reserved != null) used.Add((reserved.Col, reserved.Row));
        foreach (var (id, pos) in pinned)
        {
            if (!used.Add((pos.Col, pos.Row))) { flowed.Insert(0, id); continue; }
            current.Add(ToLayoutKey(cfg, id, pos, locale));
        }

        var queue = new Queue<string>(flowed);
        while (true)
        {
            for (var row = 0; row < grid.Rows && queue.Count > 0; row++)
                for (var col = 0; col < grid.Cols && queue.Count > 0; col++)
                    if (used.Add((col, row)))
                        current.Add(ToLayoutKey(cfg, queue.Dequeue(), new Pos(col, row), locale));
            pages.Add(current);
            if (queue.Count == 0) break;
            current = [];
            used = [];
        }
        return pages;
    }

    private static LayoutKey ToLayoutKey(LayoutConfig cfg, string id, Pos pos, string? locale)
    {
        if (!cfg.Keys.TryGetValue(id, out var k))
            return new LayoutKey { Id = id, Pos = pos, Label = id, Icon = "help", Looks = new() { ["off"] = new Look(Color: "grey") } };

        return new LayoutKey
        {
            Id = id,
            Pos = pos,
            Label = Localize(k.ShortLabel, locale) is { Length: > 0 } shortLabel ? shortLabel : Localize(k.Label, locale), // M33
            Icon = IconOrNull(k.Icon),
            Looks = BuildLooks(k, locale),
            HasLongPress = k.LongPress is { Count: > 0 } ? true : null,
            Hold = k.Actions is [JsonObject one] && Actions.HoldActions.Is(one["do"]?.GetValue<string>()) ? true : null,
            Folder = k.Folder,
        };
    }

    private static Dictionary<string, Look>? BuildLooks(ResolvedKey k, string? locale)
    {
        var looks = new Dictionary<string, Look>();
        if (k.Looks != null)
        {
            foreach (var (name, node) in k.Looks)
            {
                if (node is not JsonObject o) continue;
                looks[name] = new Look(o["color"]?.GetValue<string>(), IconOrNull(o["icon"]?.GetValue<string>()), Localize(o["label"], locale));
            }
        }
        if (k.State != null)
        {
            // Default "on" colour (docs/recipes.md §2) when the config doesn't set one.
            var on = looks.GetValueOrDefault("on") ?? new Look();
            if (on.Color == null) looks["on"] = on with { Color = DefaultOnColor(k.State) };
        }
        return looks.Count > 0 ? looks : null;
    }

    internal static string DefaultOnColor(string state) =>
        state.Contains("muted") || state.Contains("recording") || state.Contains("streaming") ? "red"
        : state.Contains("app.running") ? "green"
        : "amber";

    /// <summary>Custom pictures go out as "img:&lt;sha256&gt;" (saved by the editor, served at /img); other "img:" names are not served yet.</summary>
    private static string? IconOrNull(string? icon) =>
        icon != null && icon.StartsWith("img:") && !(icon.Length == 68 && icon[4..].All(Uri.IsHexDigit)) ? null : icon;

    internal static string? Localize(JsonNode? node, string? locale)
    {
        switch (node)
        {
            case null: return null;
            case JsonValue v: return v.TryGetValue<string>(out var s) ? s : v.ToString();
            case JsonObject o:
                var lang = locale?.Split('-')[0];
                if (lang != null && o[lang] is JsonValue lv) return lv.GetValue<string>();
                return o["en"]?.GetValue<string>() ?? o.FirstOrDefault().Value?.GetValue<string>();
            default: return node.ToString();
        }
    }
}
