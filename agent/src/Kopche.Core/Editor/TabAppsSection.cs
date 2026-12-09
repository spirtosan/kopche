using System.Diagnostics;
using System.Text.Json.Nodes;
using Kopche.Core.Layout;

namespace Kopche.Core.Editor;

/// <summary>
/// M34 "Which app opens which tab" (PC editor: tab menu → "Opens when…"). <c>section</c> answers
/// <c>{ tabs[]{ id, name, apps[] }, running[]{ exe, name } }</c>: each tab's programs (layout <c>autoSwitch.processes</c>)
/// and the programs with a window now (window titles are never read). <c>section-change</c> takes
/// <c>{ action: set, profileId, apps[] }</c>: the tab's whole list (empty = no program opens it). A program can open
/// only one tab, so it leaves any other tab's list. Undoable from the PC editor; the decks get it with the usual reload.
/// </summary>
public sealed class TabAppsSection : IEditorSection
{
    public const string SectionId = "tabs.apps";
    public const int MaxApps = 20;

    public string Id => SectionId;

    public JsonObject Get(string? locale, ILayoutStore layout)
    {
        var root = layout.Read();
        var tabs = new JsonArray();
        foreach (var p in (root["profiles"] as JsonArray ?? []).OfType<JsonObject>())
            tabs.Add(new JsonObject
            {
                ["id"] = p["id"]?.GetValue<string>(),
                ["name"] = LayoutBuilder.Localize(p["name"], locale) ?? p["id"]?.GetValue<string>(),
                ["apps"] = new JsonArray(Apps(p).Select(a => (JsonNode)a).ToArray()),
            });
        return new JsonObject
        {
            ["tabs"] = tabs,
            ["running"] = new JsonArray(RunningPrograms.List().Select(a => (JsonNode)new JsonObject { ["exe"] = a.Exe, ["name"] = a.Name }).ToArray()),
        };
    }

    public async Task<JsonObject?> ChangeAsync(JsonObject change, string? locale, ILayoutStore layout)
    {
        if (change["action"]?.GetValue<string>() != "set") throw new EditException("edit.invalid", "action must be 'set'");
        var profileId = change["profileId"]?.GetValue<string>() ?? throw new EditException("edit.invalid", "'profileId' is missing");
        var apps = Clean((change["apps"] as JsonArray ?? []).Select(a => a?.GetValue<string>()));
        await layout.EditAsync("tab-apps", root => Set(root, profileId, apps), undoable: true);
        return new JsonObject { ["apps"] = new JsonArray(apps.Select(a => (JsonNode)a).ToArray()) };
    }

    /// <summary>Puts <paramref name="apps"/> on the tab and takes them off every other tab. False = nothing changed.</summary>
    internal static bool Set(JsonObject root, string profileId, IReadOnlyList<string> apps)
    {
        var target = LayoutEditor.Profile(root, profileId);
        var changed = false;
        foreach (var p in (root["profiles"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var now = Apps(p);
            var next = p == target ? apps.ToList() : now.Where(a => !apps.Any(x => Same(x, a))).ToList();
            if (now.SequenceEqual(next)) continue;
            changed = true;
            if (next.Count == 0) { p.Remove("autoSwitch"); continue; }
            var auto = p["autoSwitch"] as JsonObject ?? new JsonObject();
            auto["processes"] = new JsonArray(next.Select(a => (JsonNode)a).ToArray());
            p["autoSwitch"] = auto;
        }
        return changed;
    }

    private static List<string> Apps(JsonObject profile) =>
        (profile["autoSwitch"]?["processes"] as JsonArray ?? []).Select(x => x?.GetValue<string>()).OfType<string>().ToList();

    /// <summary>Same program: names match with or without ".exe", in any case (as the deck switching does).</summary>
    internal static bool Same(string a, string b) => string.Equals(Bare(a), Bare(b), StringComparison.OrdinalIgnoreCase);

    private static string Bare(string s) => s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s;

    /// <summary>File names only ("C:\Games\x.exe" → "x.exe"), ".exe" added, no doubles, at most <see cref="MaxApps"/>.</summary>
    internal static List<string> Clean(IEnumerable<string?> names)
    {
        var list = new List<string>();
        foreach (var raw in names)
        {
            var name = (raw ?? "").Trim().Split('\\', '/').Last().Trim();
            if (name.Length == 0) continue;
            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name += ".exe";
            if (name.Length > 100 || name.IndexOfAny(Bad) >= 0) throw new EditException("edit.invalid", $"'{name}' is not a program name");
            if (list.Any(x => Same(x, name))) continue;
            list.Add(name);
        }
        if (list.Count > MaxApps) throw new EditException("edit.invalid", $"at most {MaxApps} programs per tab");
        return list;
    }

    private static readonly char[] Bad = [':', '*', '?', '"', '<', '>', '|'];
}

/// <summary>Programs with a window now, one per .exe, with their own description as the name. Window titles are not read.</summary>
public static class RunningPrograms
{
    public sealed record Program(string Exe, string Name);

    /// <summary>Guide pictures (--demo): a fixed list instead of this PC's own programs.</summary>
    public static IReadOnlyList<Program>? Demo { get; set; }

    /// <summary>Windows' own parts and Kopche: never a program you would switch tabs for.</summary>
    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "ApplicationFrameHost.exe", "TextInputHost.exe", "SystemSettings.exe", "ShellExperienceHost.exe",
        "SearchHost.exe", "StartMenuExperienceHost.exe", "Kopche.Agent.exe", "conhost.exe", "LockApp.exe",
    };

    public static IReadOnlyList<Program> List()
    {
        if (Demo != null) return Demo;
        var self = Environment.ProcessId;
        var list = new Dictionary<string, Program>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == self || p.MainWindowHandle == IntPtr.Zero) continue;
                    var exe = p.ProcessName + ".exe";
                    if (Skip.Contains(exe) || list.ContainsKey(exe)) continue;
                    string? name = null;
                    try { name = p.MainModule?.FileVersionInfo.FileDescription; }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                    list[exe] = new Program(exe, string.IsNullOrWhiteSpace(name) ? p.ProcessName : name.Trim());
                }
                catch (InvalidOperationException) { } // it just ended
            }
        }
        return list.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
