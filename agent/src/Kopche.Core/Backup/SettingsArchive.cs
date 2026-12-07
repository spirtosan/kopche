using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Kopche.Core.Backup;

/// <summary>Why a restore point was made. The label people see is built from this in their language.</summary>
public static class PointReason
{
    public const string Manual = "manual";            // "Save restore point" (tray, PC editor, phone)
    public const string BeforeEdit = "before-edit";   // first change after a quiet time
    public const string DuringEdit = "during-edit";   // a long editing session: at most one every 20 minutes
    public const string Auto = "auto";                // 30 minutes after the last change: the finished state
    public const string BeforeImport = "before-import";
    public const string BeforeRestore = "before-restore";
    public const string Export = "export";
    public const string Unknown = "unknown";          // an older zip without a manifest
}

/// <summary>The small manifest inside every zip (<c>kopche-backup.json</c>) and next to every restore point.</summary>
public sealed record BackupManifest
{
    public int Format { get; init; } = SettingsArchive.Format;
    /// <summary>"point" (a restore point) or "export" (Export settings…).</summary>
    public string Kind { get; init; } = "point";
    public DateTimeOffset Created { get; init; }
    public string Reason { get; init; } = PointReason.Manual;
    /// <summary>Where the change was (a tab name), or how many keys changed: used in the label.</summary>
    public string? Detail { get; init; }
    /// <summary>The name the person gave it (null = an automatic label).</summary>
    public string? Name { get; init; }
    /// <summary>Kept until the person deletes it (made by hand or renamed by the person).</summary>
    public bool Kept { get; init; }
    public bool FromOtherPc { get; init; }
    public string KopcheVersion { get; init; } = "0.0.0";
    /// <summary>The PC that made it (agent id; not secret, it is also in the network announcement) and its name.</summary>
    public string? PcId { get; init; }
    public string? PcName { get; init; }
    /// <summary>Exports with "Include restore points": the points inside (backups/&lt;id&gt;.zip).</summary>
    public List<string>? Points { get; init; }
    /// <summary>M26: the zip has an OBS part (<c>obs/</c>; "Include OBS scenes and settings" was on).</summary>
    public ObsBackup.Part? Obs { get; init; }

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

/// <summary>A zip that can't be used, with a message for people (code is stable, for tests and the editors).</summary>
public sealed class BackupException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>What one zip holds, read and checked, ready to be put back.</summary>
public sealed class ArchiveContents
{
    public required BackupManifest Manifest { get; init; }
    /// <summary>Settings files (relative path → bytes), settings.json in its portable form.</summary>
    public required SortedDictionary<string, byte[]> Files { get; init; }
    public Dictionary<string, byte[]> Images { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Restore points carried in an export (id → zip bytes).</summary>
    public Dictionary<string, byte[]> Points { get; init; } = new(StringComparer.Ordinal);
    /// <summary>True when an older format was converted on reading.</summary>
    public bool Converted { get; init; }
    /// <summary>M26: the OBS part (zip path under <c>obs/</c> → bytes); empty when there is none.</summary>
    public Dictionary<string, byte[]> Obs { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Reads and writes Kopche settings zips (restore points and exports share one format). Layout:
/// <c>kopche-backup.json</c> (manifest), <c>settings/…</c> (the settings files), <c>images/…</c> (exports), and
/// <c>backups/&lt;id&gt;.zip</c> (exports with restore points). Format 1 is the first; a zip without a manifest
/// (format 0: a settings folder zipped by hand, or an older Kopche) is converted on reading; a newer format is refused.
/// </summary>
public static class SettingsArchive
{
    public const int Format = 1;
    public const string ManifestName = "kopche-backup.json";
    private const long MaxEntryBytes = 64L * 1024 * 1024;

    public static byte[] Write(BackupManifest manifest, IReadOnlyDictionary<string, byte[]> files,
        IReadOnlyDictionary<string, byte[]>? images = null, IReadOnlyDictionary<string, byte[]>? points = null,
        IReadOnlyDictionary<string, byte[]>? obs = null)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, ManifestName, JsonSerializer.SerializeToUtf8Bytes(manifest, BackupManifest.Json));
            foreach (var (rel, bytes) in files) Add(zip, "settings/" + rel, bytes);
            foreach (var (rel, bytes) in images ?? new Dictionary<string, byte[]>()) Add(zip, rel, bytes, CompressionLevel.NoCompression);
            foreach (var (id, bytes) in points ?? new Dictionary<string, byte[]>()) Add(zip, $"backups/{id}.zip", bytes, CompressionLevel.NoCompression);
            foreach (var (rel, bytes) in obs ?? new Dictionary<string, byte[]>()) Add(zip, rel, bytes);
        }
        return ms.ToArray();
    }

    private static void Add(ZipArchive zip, string name, byte[] bytes, CompressionLevel level = CompressionLevel.Optimal)
    {
        var e = zip.CreateEntry(name, level);
        using var s = e.Open();
        s.Write(bytes);
    }

    /// <summary>Reads and checks a zip. Throws <see cref="BackupException"/> for anything that can't be used.</summary>
    public static ArchiveContents Read(byte[] zipBytes)
    {
        ZipArchive zip;
        try { zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read); }
        catch (InvalidDataException) { throw new BackupException("backup.broken", "This file is not a Kopche settings file (or it is damaged)."); }
        using (zip)
        {
            var entries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var e in zip.Entries)
                {
                    if (e.FullName.EndsWith('/')) continue; // a folder
                    if (e.Length > MaxEntryBytes) throw new BackupException("backup.broken", $"'{e.FullName}' is too big.");
                    using var s = e.Open();
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    entries[e.FullName.Replace('\\', '/')] = ms.ToArray();
                }
            }
            catch (InvalidDataException) { throw new BackupException("backup.broken", "The file is damaged (it can't be unpacked)."); }

            BackupManifest manifest;
            var converted = false;
            SortedDictionary<string, byte[]> files;
            if (entries.TryGetValue(ManifestName, out var mf))
            {
                JsonNode? node;
                try { node = JsonNode.Parse(SettingsFiles.StripBom(mf)); }
                catch (JsonException) { throw new BackupException("backup.broken", "The file's description (kopche-backup.json) is damaged."); }
                var format = node?["format"] is JsonValue fv && fv.TryGetValue<int>(out var f) ? f : 0;
                if (format > Format)
                    throw new BackupException("backup.newer", $"This file was made by a newer Kopche (format {format}). Update Kopche on this PC, then try again.");
                if (format < 1) throw new BackupException("backup.broken", "The file's description (kopche-backup.json) has no format.");
                manifest = node.Deserialize<BackupManifest>(BackupManifest.Json) ?? throw new BackupException("backup.broken", "The file's description is empty.");
                files = Collect(entries, "settings/");
            }
            else
            {
                // Format 0: a settings folder zipped as it is (maybe inside one top folder, e.g. "Kopche/").
                var prefix = FindSettingsRoot(entries.Keys)
                    ?? throw new BackupException("backup.broken", "This file has no Kopche settings in it (no layouts/default.json).");
                files = Collect(entries, prefix);
                if (files.TryGetValue("settings.json", out var s)) files["settings.json"] = SettingsFiles.Portable(s);
                manifest = new BackupManifest { Kind = "export", Reason = PointReason.Unknown, Created = Newest(zip, prefix) };
                converted = true;
                // Keep its pictures under images/ (same place as format 1).
                foreach (var (name, bytes) in entries.ToList())
                    if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && SettingsFiles.IsImagePath(name[prefix.Length..]))
                        entries[name[prefix.Length..]] = bytes;
            }

            Check(files);
            var images = entries.Where(e => SettingsFiles.IsImagePath(e.Key))
                .ToDictionary(e => e.Key.ToLowerInvariant(), e => e.Value, StringComparer.OrdinalIgnoreCase);
            var points = entries.Where(e => e.Key.StartsWith("backups/", StringComparison.OrdinalIgnoreCase) && e.Key.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(e => Path.GetFileNameWithoutExtension(e.Key), e => e.Value, StringComparer.Ordinal);
            var obs = entries.Where(e => e.Key.StartsWith(ObsBackup.Prefix, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(e => e.Key, e => e.Value, StringComparer.OrdinalIgnoreCase);
            return new ArchiveContents { Manifest = manifest with { Format = Format }, Files = files, Images = images, Points = points, Converted = converted, Obs = obs };
        }
    }

    private static string? FindSettingsRoot(IEnumerable<string> names) =>
        names.Select(n => n.Replace('\\', '/'))
            .Where(n => n.EndsWith("layouts/default.json", StringComparison.OrdinalIgnoreCase))
            .Select(n => n[..^"layouts/default.json".Length])
            .Where(p => p.Count(c => c == '/') <= 1)
            .OrderBy(p => p.Length).FirstOrDefault();

    private static DateTimeOffset Newest(ZipArchive zip, string prefix) =>
        zip.Entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(e => e.LastWriteTime).DefaultIfEmpty(DateTimeOffset.UtcNow).Max();

    private static SortedDictionary<string, byte[]> Collect(Dictionary<string, byte[]> entries, string prefix)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, bytes) in entries)
        {
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var rel = name[prefix.Length..];
            if (SettingsFiles.IsSettingsPath(rel)) files[rel] = bytes;
        }
        return files;
    }

    /// <summary>Every file must be JSON, and the main layout must be there: a half zip changes nothing.</summary>
    private static void Check(SortedDictionary<string, byte[]> files)
    {
        if (!files.ContainsKey("layouts/default.json"))
            throw new BackupException("backup.broken", "The keys (layouts/default.json) are missing from this file.");
        foreach (var (rel, bytes) in files)
            if (SettingsFiles.Parse(bytes) is not JsonObject and not JsonArray)
                throw new BackupException("backup.broken", $"'{rel}' in this file is damaged (not valid JSON).");
    }

    /// <summary>Manifest of a zip without reading the rest (null when it has none or it can't be read).</summary>
    public static BackupManifest? PeekManifest(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var e = zip.GetEntry(ManifestName);
            if (e == null) return null;
            using var s = e.Open();
            return JsonSerializer.Deserialize<BackupManifest>(s, BackupManifest.Json);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public static string Text(this byte[] b) => Encoding.UTF8.GetString(SettingsFiles.StripBom(b));
}
