using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Kopche.Core.Backup;

/// <summary>
/// Which files in the settings folder are "the person's settings" (what restore points, Export and Import carry), and
/// how settings.json is made portable. Carried: <c>settings.json</c> (without secrets and without this-PC-only values),
/// <c>layouts/*.json</c>, <c>recipes/*.json</c>, <c>audio-groups.json</c>, <c>obs-slots.json</c>, <c>obs-sources.json</c>,
/// and the key pictures the layouts use (<c>images/</c>, exports only: pictures are stored by content and never change,
/// so restore points don't need their own copy). Never carried: <c>devices.json</c> (paired phones), <c>agent.json</c>
/// (this PC's id), <c>logs/</c>, <c>apps-seen.json</c>, <c>state.json</c> (what is muted right now), <c>obs-scenes.json</c>
/// (a cache of OBS's scene list), <c>backups/</c>, any password or token.
/// </summary>
public static class SettingsFiles
{
    /// <summary>Single files at the top of the settings folder.</summary>
    public static readonly string[] TopFiles = ["settings.json", "audio-groups.json", "obs-slots.json", "obs-sources.json"];
    public static readonly string[] Folders = ["layouts", "recipes"];

    /// <summary>
    /// settings.json values that belong to this PC (its network port, its own OBS connection, Start with Windows…).
    /// They are left out of every zip, and kept from this PC when a zip is put back.
    /// </summary>
    public static readonly string[] MachineOnly =
        ["port", "bindAddress", "testEndpoint", "testPort", "startAtLogin", "autoAdbReverse", "adbPath", "editor", "backup"];

    /// <summary>Inside "obs": the connection to OBS on this PC (host, port, password). Scene choices etc. travel.</summary>
    public static readonly string[] ObsMachineOnly = ["host", "port", "password", "enabled"];

    private static readonly JsonDocumentOptions DocOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static bool IsSettingsPath(string rel)
    {
        rel = rel.Replace('\\', '/');
        if (TopFiles.Contains(rel, StringComparer.OrdinalIgnoreCase)) return true;
        var parts = rel.Split('/');
        return parts.Length == 2 && Folders.Contains(parts[0], StringComparer.OrdinalIgnoreCase)
               && parts[1].EndsWith(".json", StringComparison.OrdinalIgnoreCase) && parts[1].Length > 5 && !parts[1].StartsWith('.')
               && !Config.ConfigRescue.IsBroken(parts[1]); // moved aside at start-up (M18): not a setting
    }

    public static bool IsImagePath(string rel) =>
        Regex.IsMatch(rel.Replace('\\', '/'), "^images/[0-9a-f]{64}\\.(png|jpg)$", RegexOptions.IgnoreCase);

    /// <summary>The settings files as they are now (portable form): relative path → bytes. Pictures not included.</summary>
    public static SortedDictionary<string, byte[]> Read(string configDir)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in TopFiles)
        {
            var path = Path.Combine(configDir, name);
            if (File.Exists(path)) files[name] = ReadShared(path);
        }
        foreach (var folder in Folders)
        {
            var dir = Path.Combine(configDir, folder);
            if (!Directory.Exists(dir)) continue;
            foreach (var path in Directory.EnumerateFiles(dir, "*.json").Order(StringComparer.OrdinalIgnoreCase))
            {
                var rel = folder + "/" + Path.GetFileName(path);
                if (IsSettingsPath(rel)) files[rel] = ReadShared(path);
            }
        }
        if (files.TryGetValue("settings.json", out var s)) files["settings.json"] = Portable(s);
        return files;
    }

    /// <summary>Reads a file another program may have open for writing (a moment of retry while it is replaced).</summary>
    internal static byte[] ReadShared(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var ms = new MemoryStream();
                f.CopyTo(ms);
                return ms.ToArray();
            }
            catch (IOException) when (attempt < 10) { Thread.Sleep(30 * attempt); }
        }
    }

    /// <summary>settings.json without secrets and this-PC-only values. Unreadable JSON is kept as it is (nothing to strip).</summary>
    public static byte[] Portable(byte[] settingsJson)
    {
        if (Parse(settingsJson) is not JsonObject o) return settingsJson;
        foreach (var k in MachineOnly) o.Remove(k);
        if (o["obs"] is JsonObject obs) foreach (var k in ObsMachineOnly) obs.Remove(k);
        StripSecrets(o);
        return Encoding.UTF8.GetBytes(o.ToJsonString(WriteOptions));
    }

    /// <summary>Removes every field that looks like a secret, anywhere (password, token, secret, apiKey…).</summary>
    internal static void StripSecrets(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Select(p => p.Key).ToList())
                    if (LooksSecret(key)) o.Remove(key);
                    else StripSecrets(o[key]);
                break;
            case JsonArray a:
                foreach (var item in a) StripSecrets(item);
                break;
        }
    }

    internal static bool LooksSecret(string key)
    {
        var k = key.ToLowerInvariant();
        return k.Contains("password") || k.Contains("token") || k.Contains("secret") || k.Contains("apikey") || k.Contains("api_key");
    }

    /// <summary>
    /// The settings.json to write when a zip is put back: the zip's portable settings plus this PC's own values
    /// (port, OBS connection and password, Start with Windows…) from <paramref name="current"/>.
    /// </summary>
    public static byte[] MergeForThisPc(byte[]? fromZip, byte[]? current)
    {
        var incoming = fromZip != null ? Parse(fromZip) as JsonObject : null;
        var here = current != null ? Parse(current) as JsonObject : null;
        if (incoming == null) return current ?? "{}"u8.ToArray();
        StripSecrets(incoming);
        if (here != null)
        {
            foreach (var k in MachineOnly)
            {
                incoming.Remove(k);
                if (here[k] is { } v) incoming[k] = v.DeepClone();
            }
            if (here["obs"] is JsonObject hereObs)
            {
                var obs = incoming["obs"] as JsonObject ?? (JsonObject)(incoming["obs"] = new JsonObject());
                foreach (var k in ObsMachineOnly)
                    if (hereObs[k] is { } v) obs[k] = v.DeepClone();
            }
        }
        return Encoding.UTF8.GetBytes(incoming.ToJsonString(WriteOptions));
    }

    internal static JsonNode? Parse(byte[] json)
    {
        try { return JsonNode.Parse(StripBom(json), documentOptions: DocOptions); }
        catch (JsonException) { return null; }
    }

    internal static byte[] StripBom(byte[] b) => b is [0xEF, 0xBB, 0xBF, ..] ? b[3..] : b;

    /// <summary>Picture hashes the layouts use ("img:&lt;sha256&gt;" anywhere in a layout or recipe file).</summary>
    public static HashSet<string> UsedImages(IReadOnlyDictionary<string, byte[]> files)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rel, bytes) in files)
        {
            if (!rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (Match m in Regex.Matches(Encoding.UTF8.GetString(bytes), "img:([0-9a-fA-F]{64})"))
                used.Add(m.Groups[1].Value.ToLowerInvariant());
        }
        return used;
    }

    /// <summary>A short fingerprint of a set of files (to see "nothing changed").</summary>
    public static string Fingerprint(IReadOnlyDictionary<string, byte[]> files)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (rel, bytes) in files.OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase))
        {
            sha.AppendData(Encoding.UTF8.GetBytes(rel.ToLowerInvariant() + "\n"));
            sha.AppendData(SHA256.HashData(bytes));
        }
        return Convert.ToHexString(sha.GetHashAndReset())[..16].ToLowerInvariant();
    }

    /// <summary>How many key definitions differ between two layout sets (added, removed or changed).</summary>
    public static int KeysChanged(IReadOnlyDictionary<string, byte[]> before, IReadOnlyDictionary<string, byte[]> after)
    {
        static Dictionary<string, string> Keys(IReadOnlyDictionary<string, byte[]> files)
        {
            var all = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (rel, bytes) in files)
            {
                if (!rel.StartsWith("layouts/", StringComparison.OrdinalIgnoreCase)) continue;
                if (Parse(bytes)?["keys"] is not JsonObject keys) continue;
                foreach (var (id, def) in keys) all[rel + "#" + id] = def?.ToJsonString() ?? "null";
            }
            return all;
        }
        var a = Keys(before);
        var b = Keys(after);
        return a.Keys.Union(b.Keys).Count(k => !a.TryGetValue(k, out var x) || !b.TryGetValue(k, out var y) || x != y);
    }

    /// <summary>What a set of files holds, for "what is inside" (tabs, keys, recipe files, pictures).</summary>
    public static (int Tabs, int Keys, int RecipeFiles) Count(IReadOnlyDictionary<string, byte[]> files)
    {
        int tabs = 0, keys = 0, recipes = 0;
        foreach (var (rel, bytes) in files)
        {
            if (rel.StartsWith("recipes/", StringComparison.OrdinalIgnoreCase)) { recipes++; continue; }
            if (!rel.StartsWith("layouts/", StringComparison.OrdinalIgnoreCase)) continue;
            var root = Parse(bytes);
            tabs += (root?["profiles"] as JsonArray)?.Count ?? 0;
            keys += (root?["keys"] as JsonObject)?.Count ?? 0;
        }
        return (tabs, keys, recipes);
    }
}
