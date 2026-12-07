using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Config;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Backup;

/// <summary>
/// M26 "Include OBS scenes and settings": an opt-in OBS part in restore points made by hand, exports and the weekly
/// copy, so OBS can be put back after a reinstall.
/// <para>
/// Carried (zip folder <c>obs/</c>): <c>config/</c> = OBS's scene collections (<c>basic/scenes/*.json</c>), its
/// profiles (<c>basic/profiles/*/</c>, <b>never</b> <c>service.json</c>: it holds the stream key) and
/// <c>global.ini</c> / <c>user.ini</c>; <c>files/</c> = pictures and other small files the scenes use (by their
/// full path, e.g. <c>files/C/streaming/brb.png</c>); <c>stream/</c> = the person's stream folder (pictures, scripts).
/// Never: <c>plugin_config/</c> (the OBS WebSocket password), logs, crash reports, a Twitch login.
/// Limits: one file up to 20 MB, all together up to 150 MB; bigger files are skipped and named.
/// </para>
/// <para>
/// Putting it back is a separate step, only while OBS is closed (OBS rewrites its files when it quits). Before
/// writing, the OBS files it replaces are copied to <c>%APPDATA%\obs-studio-before-restore-&lt;time&gt;</c>.
/// The choice lives in <c>obs-backup.json</c>: this PC only.
/// </para>
/// </summary>
public sealed class ObsBackup
{
    public const long MaxFile = 20L * 1024 * 1024, MaxTotal = 150L * 1024 * 1024;
    public const string Prefix = "obs/";

    public sealed record Choice(bool Include = false, string? StreamFolder = null);

    /// <summary>What the OBS part of a zip holds (in the manifest).</summary>
    public sealed record Part(string? StreamFolder, int Files, List<string>? Skipped);

    /// <summary>What putting OBS back did.</summary>
    public sealed record Restored(int Config, int Files, int Stream, string SafetyCopy);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string _file;
    private readonly ILogger _log;
    private readonly Lock _gate = new();
    private Choice _choice;

    /// <summary>OBS's settings folder (%APPDATA%\obs-studio; tests use their own).</summary>
    public string ObsDir { get; }

    /// <summary>Is OBS running? (Tests replace it.)</summary>
    public Func<bool> ObsRunning { get; set; } = () =>
        new[] { "obs64", "obs32", "obs" }.Any(n => { var p = Process.GetProcessesByName(n); foreach (var x in p) x.Dispose(); return p.Length > 0; });

    public ObsBackup(AgentOptions options, ILogger<ObsBackup> log, string? obsDir = null)
    {
        _log = log;
        _file = Path.Combine(options.ConfigDir, "obs-backup.json");
        ObsDir = obsDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio");
        _choice = Load();
    }

    public Choice Current { get { lock (_gate) return _choice; } }

    public event Action? Changed;

    public void Set(bool include, string? streamFolder)
    {
        streamFolder = string.IsNullOrWhiteSpace(streamFolder) ? null : Path.GetFullPath(streamFolder.Trim());
        lock (_gate) _choice = new Choice(include, streamFolder);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            RestorePointStore.WriteAtomic(_file, JsonSerializer.SerializeToUtf8Bytes(_choice, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log.LogWarning("Could not save obs-backup.json: {Msg}", e.Message); }
        Changed?.Invoke();
    }

    private Choice Load()
    {
        try { if (File.Exists(_file)) return JsonSerializer.Deserialize<Choice>(File.ReadAllBytes(_file), Json) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException) { _log.LogWarning("obs-backup.json unreadable: {Msg}", e.Message); }
        return new();
    }

    // ---------- collecting ----------

    /// <summary>The OBS part for a zip (null when the tick is off or OBS has no settings on this PC).</summary>
    public (Dictionary<string, byte[]> files, Part part)? Collect()
    {
        var choice = Current;
        if (!choice.Include) return null;
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var skipped = new List<string>();
        long total = 0;
        bool Take(string zipPath, string path)
        {
            try
            {
                var len = new FileInfo(path).Length;
                if (len > MaxFile || total + len > MaxTotal) { skipped.Add(path); return false; }
                files[zipPath] = SettingsFiles.ReadShared(path);
                total += len;
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped.Add(path); return false; }
        }

        if (Directory.Exists(ObsDir))
        {
            foreach (var (rel, path) in ConfigFiles(ObsDir)) Take(Prefix + "config/" + rel, path);
            var streamRoot = choice.StreamFolder;
            foreach (var used in UsedFiles(ObsDir))
            {
                if (streamRoot != null && IsInside(used, streamRoot)) continue; // comes with the stream folder
                if (File.Exists(used)) Take(Prefix + "files/" + ToZipPath(used), used);
            }
        }
        if (choice.StreamFolder is { } folder && Directory.Exists(folder))
            foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
                Take(Prefix + "stream/" + Path.GetRelativePath(folder, path).Replace('\\', '/'), path);
        if (files.Count == 0) return null;
        if (skipped.Count > 0) _log.LogInformation("OBS backup: {N} file(s) left out (too big or unreadable)", skipped.Count);
        return (files, new Part(choice.StreamFolder, files.Count, skipped.Count > 0 ? skipped : null));
    }

    /// <summary>OBS's own settings files to carry: scene collections, profiles (no service.json), global.ini, user.ini.</summary>
    public static IEnumerable<(string rel, string path)> ConfigFiles(string obsDir)
    {
        foreach (var name in new[] { "global.ini", "user.ini" })
            if (File.Exists(Path.Combine(obsDir, name))) yield return (name, Path.Combine(obsDir, name));
        var scenes = Path.Combine(obsDir, "basic", "scenes");
        if (Directory.Exists(scenes))
            foreach (var p in Directory.EnumerateFiles(scenes, "*.json").Order(StringComparer.OrdinalIgnoreCase))
                yield return ("basic/scenes/" + Path.GetFileName(p), p);
        var profiles = Path.Combine(obsDir, "basic", "profiles");
        if (Directory.Exists(profiles))
            foreach (var dir in Directory.EnumerateDirectories(profiles).Order(StringComparer.OrdinalIgnoreCase))
                foreach (var p in Directory.EnumerateFiles(dir).Order(StringComparer.OrdinalIgnoreCase))
                {
                    var name = Path.GetFileName(p);
                    if (IsSecret(name) || name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) continue;
                    yield return ($"basic/profiles/{Path.GetFileName(dir)}/{name}", p);
                }
    }

    /// <summary>service.json holds the stream key (and a Twitch / YouTube login): never carried, never overwritten.</summary>
    public static bool IsSecret(string fileName) => fileName.Equals("service.json", StringComparison.OrdinalIgnoreCase);

    /// <summary>Full file paths the scene collections point to (pictures, videos, scripts…), each once.</summary>
    public static IReadOnlyList<string> UsedFiles(string obsDir)
    {
        var found = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var scenes = Path.Combine(obsDir, "basic", "scenes");
        if (!Directory.Exists(scenes)) return [];
        foreach (var p in Directory.EnumerateFiles(scenes, "*.json"))
        {
            JsonNode? root;
            try { root = JsonNode.Parse(SettingsFiles.StripBom(SettingsFiles.ReadShared(p))); }
            catch (Exception e) when (e is JsonException or IOException) { continue; }
            Walk(root, found);
        }
        return found.ToList();
    }

    private static void Walk(JsonNode? n, SortedSet<string> found)
    {
        switch (n)
        {
            case JsonObject o: foreach (var (_, v) in o) Walk(v, found); break;
            case JsonArray a: foreach (var v in a) Walk(v, found); break;
            case JsonValue v when v.TryGetValue<string>(out var s) && s.Length > 3 && s.Length < 400
                                  && char.IsAsciiLetter(s[0]) && s[1] == ':' && (s[2] is '/' or '\\') && s.IndexOfAny(Path.GetInvalidPathChars()) < 0:
                found.Add(Path.GetFullPath(s));
                break;
        }
    }

    private static bool IsInside(string path, string folder) =>
        Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>"C:\streaming\brb.png" → "C/streaming/brb.png".</summary>
    public static string ToZipPath(string fullPath) => fullPath[0] + "/" + fullPath[3..].Replace('\\', '/');

    private static string FromZipPath(string zipPath) => zipPath[0] + @":\" + zipPath[2..].Replace('/', '\\');

    // ---------- putting back ----------

    public static bool Has(ArchiveContents c) => c.Obs.Count > 0;

    /// <summary>
    /// Puts the OBS part of a zip back. OBS must be closed (<c>backup.obs-running</c>). The OBS files it replaces are
    /// copied first. Extra scene collections and the stream key on this PC stay as they are.
    /// </summary>
    public Restored Restore(ArchiveContents c, DateTimeOffset now)
    {
        if (!Has(c)) throw new BackupException("backup.no-obs", "This backup has no OBS part.");
        if (ObsRunning()) throw new BackupException("backup.obs-running", "Close OBS first: it writes its files when it quits.");
        var safety = ObsDir.TrimEnd('\\', '/') + "-before-restore-" + now.LocalDateTime.ToString("yyyy-MM-dd-HHmmss");
        int config = 0, files = 0, stream = 0;
        var streamFolder = Current.StreamFolder ?? c.Manifest.Obs?.StreamFolder;

        // The safety copy: every OBS file that is about to be replaced.
        foreach (var (zipPath, _) in c.Obs)
            if (Target(zipPath, streamFolder) is { } target && File.Exists(target))
            {
                var rel = zipPath[Prefix.Length..];
                var copy = Path.Combine(safety, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(target, copy, overwrite: true);
            }

        foreach (var (zipPath, bytes) in c.Obs)
        {
            if (Target(zipPath, streamFolder) is not { } target) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            RestorePointStore.WriteAtomic(target, bytes);
            if (zipPath.StartsWith(Prefix + "config/", StringComparison.OrdinalIgnoreCase)) config++;
            else if (zipPath.StartsWith(Prefix + "files/", StringComparison.OrdinalIgnoreCase)) files++;
            else stream++;
        }
        _log.LogInformation("OBS put back: {Config} OBS file(s), {Files} scene file(s), {Stream} stream folder file(s); the old ones are in {Safety}",
            config, files, stream, safety);
        return new Restored(config, files, stream, safety);
    }

    /// <summary>Where a zip entry goes on this PC (null = not something to write: unknown, or a secret).</summary>
    private string? Target(string zipPath, string? streamFolder)
    {
        var rel = zipPath[Prefix.Length..];
        if (rel.Contains("..")) return null;
        if (rel.StartsWith("config/", StringComparison.OrdinalIgnoreCase))
        {
            var r = rel["config/".Length..];
            if (IsSecret(Path.GetFileName(r)) || r.StartsWith("plugin_config", StringComparison.OrdinalIgnoreCase)) return null;
            return Path.Combine(ObsDir, r.Replace('/', Path.DirectorySeparatorChar));
        }
        if (rel.StartsWith("files/", StringComparison.OrdinalIgnoreCase))
        {
            var r = rel["files/".Length..];
            return r.Length > 2 && char.IsAsciiLetter(r[0]) && r[1] == '/' ? FromZipPath(r) : null;
        }
        if (rel.StartsWith("stream/", StringComparison.OrdinalIgnoreCase) && streamFolder != null)
            return Path.Combine(streamFolder, rel["stream/".Length..].Replace('/', Path.DirectorySeparatorChar));
        return null;
    }
}
