using System.Security.Cryptography;
using System.Text.Json;

namespace Kopche.Core.Backup;

/// <summary>One restore point in the list.</summary>
public sealed record RestorePoint(string Id, BackupManifest Manifest, long Bytes)
{
    public bool Automatic => !Manifest.Kept;
}

/// <summary>
/// The restore points in <c>%APPDATA%\Kopche\backups\</c>: <c>&lt;id&gt;.zip</c> (the settings) and
/// <c>&lt;id&gt;.json</c> (its manifest: date, reason, name… — the list reads only these). Clean-up keeps the last
/// 50 automatic points plus one per day for 30 days; points made or named by the person stay until they delete them.
/// </summary>
public sealed class RestorePointStore
{
    public const int KeepLast = 50;
    public const int KeepDays = 30;

    private readonly Lock _gate = new();
    public string Dir { get; }

    public RestorePointStore(string configDir) => Dir = Path.Combine(configDir, "backups");

    public IReadOnlyList<RestorePoint> All()
    {
        if (!Directory.Exists(Dir)) return [];
        var list = new List<RestorePoint>();
        lock (_gate)
            foreach (var zip in Directory.EnumerateFiles(Dir, "*.zip"))
            {
                var id = Path.GetFileNameWithoutExtension(zip);
                if (!ValidId(id)) continue;
                var m = ReadSidecar(id) ?? SettingsArchive.PeekManifest(zip);
                if (m == null)
                {
                    // An older Kopche's point (or one without its .json): converted, not refused.
                    m = new BackupManifest { Reason = PointReason.Unknown, Created = File.GetLastWriteTimeUtc(zip) };
                }
                list.Add(new RestorePoint(id, m, new FileInfo(zip).Length));
            }
        return list.OrderByDescending(p => p.Manifest.Created).ThenByDescending(p => p.Id, StringComparer.Ordinal).ToList();
    }

    public RestorePoint? Get(string id) => ValidId(id) ? All().FirstOrDefault(p => p.Id == id) : null;

    public byte[] ReadZip(string id)
    {
        if (!ValidId(id)) throw new BackupException("backup.not-found", "No such restore point.");
        var path = Path.Combine(Dir, id + ".zip");
        if (!File.Exists(path)) throw new BackupException("backup.not-found", "This restore point is gone.");
        return File.ReadAllBytes(path);
    }

    /// <summary>Stores a point (zip written to a temp file first, then moved: never half a point).</summary>
    public RestorePoint Add(BackupManifest manifest, byte[] zip)
    {
        Directory.CreateDirectory(Dir);
        var id = NewId(manifest.Created);
        lock (_gate)
        {
            WriteAtomic(Path.Combine(Dir, id + ".zip"), zip);
            try { WriteSidecar(id, manifest); }
            catch { TryDelete(Path.Combine(Dir, id + ".zip")); throw; }
        }
        return new RestorePoint(id, manifest, zip.Length);
    }

    /// <summary>Renaming makes the point the person's: it is kept until they delete it. An empty name = automatic label again.</summary>
    public RestorePoint Rename(string id, string? name)
    {
        var p = Get(id) ?? throw new BackupException("backup.not-found", "This restore point is gone.");
        name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (name is { Length: > 60 }) name = name[..60];
        var m = p.Manifest with { Name = name, Kept = name != null || p.Manifest.Reason == PointReason.Manual };
        lock (_gate) WriteSidecar(id, m);
        return p with { Manifest = m };
    }

    public bool Delete(string id)
    {
        if (!ValidId(id)) return false;
        lock (_gate)
        {
            var zip = Path.Combine(Dir, id + ".zip");
            if (!File.Exists(zip)) return false;
            File.Delete(zip);
            TryDelete(Path.Combine(Dir, id + ".json"));
            return true;
        }
    }

    /// <summary>Which automatic points clean-up removes (pure, for tests): all but the newest 50 and the newest of each of the last 30 days.</summary>
    public static IReadOnlyList<RestorePoint> ToRemove(IReadOnlyList<RestorePoint> all, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var auto = all.Where(p => p.Automatic).OrderByDescending(p => p.Manifest.Created).ToList();
        var keep = auto.Take(KeepLast).Select(p => p.Id).ToHashSet();
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        foreach (var day in auto.GroupBy(p => TimeZoneInfo.ConvertTime(p.Manifest.Created, zone).Date))
            if ((today - day.Key).TotalDays < KeepDays) keep.Add(day.First().Id);
        return auto.Where(p => !keep.Contains(p.Id)).ToList();
    }

    public int CleanUp(DateTimeOffset now)
    {
        var n = 0;
        foreach (var p in ToRemove(All(), now))
            if (Delete(p.Id)) n++;
        return n;
    }

    // ---------- files ----------

    private BackupManifest? ReadSidecar(string id)
    {
        var path = Path.Combine(Dir, id + ".json");
        try { return File.Exists(path) ? JsonSerializer.Deserialize<BackupManifest>(File.ReadAllBytes(path), BackupManifest.Json) : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private void WriteSidecar(string id, BackupManifest m) =>
        WriteAtomic(Path.Combine(Dir, id + ".json"), JsonSerializer.SerializeToUtf8Bytes(m, BackupManifest.Json));

    /// <summary>Write to a temp file next to it, then swap: a full disk or a crash never leaves half a file.</summary>
    internal static void WriteAtomic(string path, byte[] bytes)
    {
        var tmp = path + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, bytes);
            for (var attempt = 1; ; attempt++)
            {
                try { File.Move(tmp, path, overwrite: true); return; }
                catch (IOException) when (attempt < 20) { Thread.Sleep(25 * attempt); }
                catch (UnauthorizedAccessException) when (attempt < 20) { Thread.Sleep(25 * attempt); }
            }
        }
        catch { TryDelete(tmp); throw; }
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch (Exception) { /* best effort */ } }

    private string NewId(DateTimeOffset created)
    {
        string id;
        do id = $"{created.UtcDateTime:yyyyMMdd-HHmmss}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(2)).ToLowerInvariant()}";
        while (File.Exists(Path.Combine(Dir, id + ".zip")));
        return id;
    }

    /// <summary>Ids come from the editors: letters, digits and dashes only (never a path).</summary>
    public static bool ValidId(string? id) => id is { Length: > 0 and <= 64 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
}
