using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Config;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Backup;

/// <summary>Something that keeps settings in memory and must read its file again after a restore or import (e.g. OBS slots).</summary>
public interface IReloadAfterRestore
{
    void ReloadFromDisk();
}

/// <summary>A restore or import that went through: what was put back.</summary>
public sealed record RestoreDone(DateTimeOffset At, string Kind, string What, string? UndoPointId);

/// <summary>
/// Restore points, Export and Import (Part 1 of "Backups and stream privacy"). Watches the settings files (any source:
/// PC editor, phone edit mode, a file changed by hand) and makes automatic points by <see cref="RestorePointPolicy"/>;
/// saves points on request; puts a point or an imported zip back as one step (all files or none), after saving the
/// state before it, so every restore can be undone. All file changes go through <see cref="WriteLock"/>, the same lock
/// the editors use, so a restore never meets a half-saved edit.
/// </summary>
public sealed class BackupService : IDisposable
{
    private readonly AgentOptions _options;
    private readonly ILogger _log;
    private readonly TimeProvider _clock;
    private readonly RestorePointPolicy _policy = new();
    private readonly Lock _gate = new();
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly ITimer _debounce;
    private readonly ITimer _quietTimer;
    private SortedDictionary<string, byte[]> _baseline = new();
    private SortedDictionary<string, byte[]>? _sessionStart;
    private string? _hint;
    private int _applying;
    private bool _started;

    /// <summary>The one lock for writing settings files (editors, OBS sections, restore, import).</summary>
    public SemaphoreSlim WriteLock { get; } = new(1, 1);
    public RestorePointStore Points { get; }
    /// <summary>The last restore or import of this run (the PC editor shows "Settings were restored · Undo").</summary>
    public RestoreDone? LastRestore { get; private set; }

    /// <summary>After a restore or import: reload layouts, tell decks and editors.</summary>
    public event Action<RestoreDone>? Restored;
    /// <summary>The list of points changed (a point saved, renamed, deleted).</summary>
    public event Action? PointsChanged;

    private readonly IEnumerable<IReloadAfterRestore> _reloadables;

    /// <summary>M26: the opt-in OBS part (null in tests that don't need it).</summary>
    public ObsBackup? Obs { get; }

    public BackupService(AgentOptions options, ILogger<BackupService> log, TimeProvider? clock = null, IEnumerable<IReloadAfterRestore>? reloadables = null,
        ObsBackup? obs = null)
    {
        Obs = obs;
        _options = options;
        _log = log;
        _clock = clock ?? TimeProvider.System;
        _reloadables = reloadables ?? [];
        Points = new RestorePointStore(options.ConfigDir);
        _debounce = _clock.CreateTimer(_ => SafeScan(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _quietTimer = _clock.CreateTimer(_ => SafeTick(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Reads the current state and starts watching the files (the agent calls this once at start).</summary>
    public void Start(bool watch = true)
    {
        lock (_gate)
        {
            if (_started) return;
            _started = true;
            _baseline = SettingsFiles.Read(_options.ConfigDir);
        }
        if (watch) StartWatchers();
        try { Points.CleanUp(_clock.GetUtcNow()); }
        catch (Exception e) { _log.LogWarning("Restore points clean-up failed: {Msg}", e.Message); }
    }

    private void StartWatchers()
    {
        void Watch(string dir)
        {
            if (!Directory.Exists(dir)) return;
            var w = new FileSystemWatcher(dir, "*.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            w.Changed += Poke; w.Created += Poke; w.Deleted += Poke; w.Renamed += Poke;
            _watchers.Add(w);
        }
        Watch(_options.ConfigDir);
        foreach (var f in SettingsFiles.Folders) Watch(Path.Combine(_options.ConfigDir, f));
    }

    private void Poke(object? sender, FileSystemEventArgs e)
    {
        // Only settings files count (not devices.json, apps-seen.json, the scene cache…).
        var rel = Path.GetRelativePath(_options.ConfigDir, e.FullPath).Replace('\\', '/');
        if (SettingsFiles.IsSettingsPath(rel) || (e is RenamedEventArgs r && SettingsFiles.IsSettingsPath(Path.GetRelativePath(_options.ConfigDir, r.OldFullPath).Replace('\\', '/'))))
            _debounce.Change(TimeSpan.FromMilliseconds(1500), Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// Where the next change happens, for its label ("tab:Gaming", "section:obs.scenes"). The editors call this just
    /// before they write.
    /// </summary>
    public void Hint(string? where) { lock (_gate) _hint = where; }

    private void SafeScan() { try { Scan(); } catch (Exception e) { _log.LogWarning(e, "Restore points: checking for changes failed"); } }
    private void SafeTick() { try { Tick(); } catch (Exception e) { _log.LogWarning(e, "Restore points: the finished-editing point failed"); } }

    /// <summary>Compares the files with the last known state; a change may make a point (by the policy).</summary>
    public void Scan()
    {
        if (Volatile.Read(ref _applying) != 0) return;
        lock (_gate)
        {
            if (!_started) return;
            var now = _clock.GetUtcNow();
            var current = SettingsFiles.Read(_options.ConfigDir);
            if (SettingsFiles.Fingerprint(current) == SettingsFiles.Fingerprint(_baseline)) return;
            var where = _hint ?? Describe(_baseline, current);
            _hint = null;
            var act = _policy.OnChange(now);
            if (act == RestorePointPolicy.Act.SaveBefore)
            {
                Save(_baseline, PointReason.BeforeEdit, where, now);
                _sessionStart = _baseline;
            }
            else if (act == RestorePointPolicy.Act.SaveDuring) Save(_baseline, PointReason.DuringEdit, where, now);
            _baseline = current;
            if (_policy.Due is { } due) _quietTimer.Change(Max(due - now, TimeSpan.Zero) + TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>30 minutes after the last change: a point of the finished state (unless it ended where it started).</summary>
    public void Tick()
    {
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            if (_policy.OnTick(now) != RestorePointPolicy.Act.SaveFinished)
            {
                if (_policy.Due is { } due) _quietTimer.Change(Max(due - now, TimeSpan.Zero) + TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
                return;
            }
            var current = SettingsFiles.Read(_options.ConfigDir);
            var start = _sessionStart ?? _baseline;
            _sessionStart = null;
            _baseline = current;
            if (SettingsFiles.Fingerprint(current) == SettingsFiles.Fingerprint(start)) return; // changed and changed back
            Save(current, PointReason.Auto, SettingsFiles.KeysChanged(start, current).ToString(), now);
            Points.CleanUp(now);
        }
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    /// <summary>Which files changed, when no editor said where ("file:settings.json").</summary>
    private static string Describe(IReadOnlyDictionary<string, byte[]> before, IReadOnlyDictionary<string, byte[]> after)
    {
        var changed = before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(k => !before.TryGetValue(k, out var a) || !after.TryGetValue(k, out var b) || !a.AsSpan().SequenceEqual(b))
            .ToList();
        return changed.Count == 1 ? "file:" + changed[0] : "files:" + changed.Count;
    }

    // ---------- making points ----------

    private BackupManifest NewManifest(string reason, string? detail, DateTimeOffset now, string kind = "point") => new()
    {
        Kind = kind, Created = now, Reason = reason, Detail = detail,
        KopcheVersion = Server.DeckServer.AgentVersion, PcId = _options.AgentId, PcName = _options.AgentName,
    };

    private RestorePoint Save(IReadOnlyDictionary<string, byte[]> files, string reason, string? detail, DateTimeOffset now, string? name = null,
        bool withObs = false)
    {
        var obs = withObs ? Obs?.Collect() : null;
        var m = NewManifest(reason, detail, now) with { Name = name, Kept = reason == PointReason.Manual || name != null, Obs = obs?.part };
        var p = Points.Add(m, SettingsArchive.Write(m, files, obs: obs?.files));
        _log.LogInformation("Restore point {Id}: {Reason} {Detail} {Name}", p.Id, reason, detail, name);
        PointsChanged?.Invoke();
        return p;
    }

    /// <summary>"Save restore point" (tray, PC editor, phone). An empty name gets an automatic label.</summary>
    public async Task<RestorePoint> SaveNowAsync(string? name)
    {
        await WriteLock.WaitAsync();
        try
        {
            lock (_gate)
                return Save(SettingsFiles.Read(_options.ConfigDir), PointReason.Manual, null, _clock.GetUtcNow(), string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
                    withObs: true); // M26: points made by hand carry OBS too (when the tick is on); automatic ones never
        }
        finally { WriteLock.Release(); }
    }

    public RestorePoint Rename(string id, string? name)
    {
        var p = Points.Rename(id, name);
        PointsChanged?.Invoke();
        return p;
    }

    public bool Delete(string id)
    {
        var ok = Points.Delete(id);
        if (ok) PointsChanged?.Invoke();
        return ok;
    }

    // ---------- export ----------

    /// <summary>The Export zip: settings (no secrets), the pictures the keys use, and (if asked) the restore points.</summary>
    public byte[] Export(bool includePoints)
    {
        var files = SettingsFiles.Read(_options.ConfigDir);
        var points = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var used = SettingsFiles.UsedImages(files);
        if (includePoints)
            foreach (var p in Points.All())
            {
                byte[] zip;
                try { zip = Points.ReadZip(p.Id); } catch (Exception e) when (e is IOException or BackupException) { continue; }
                points[p.Id] = zip;
                try { used.UnionWith(SettingsFiles.UsedImages(SettingsArchive.Read(zip).Files)); }
                catch (BackupException) { /* a broken point travels as it is */ }
            }
        var images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var hash in used)
            foreach (var ext in new[] { "png", "jpg" })
            {
                var path = Path.Combine(_options.ConfigDir, "images", $"{hash}.{ext}");
                if (File.Exists(path)) images[$"images/{hash}.{ext}"] = File.ReadAllBytes(path);
            }
        var obs = Obs?.Collect();
        var m = NewManifest(PointReason.Export, null, _clock.GetUtcNow(), kind: "export") with { Points = points.Keys.Select(id => $"backups/{id}.zip").ToList(), Obs = obs?.part };
        return SettingsArchive.Write(m, files, images, points, obs?.files);
    }

    /// <summary>Writes the Export zip to a file (temp file first, then swapped in: never half a file).</summary>
    public void ExportTo(string path, bool includePoints) => RestorePointStore.WriteAtomic(path, Export(includePoints));

    public static string ExportFileName(DateTimeOffset now) => $"Kopche-settings-{now.LocalDateTime:yyyy-MM-dd}.zip";

    // ---------- restore and import ----------

    /// <summary>Opens a zip for Import (checked; throws <see cref="BackupException"/> with a clear message).</summary>
    public static ArchiveContents Open(byte[] zip) => SettingsArchive.Read(zip);

    public Task<RestoreDone> RestoreAsync(string pointId, string? locale = null)
    {
        var point = Points.Get(pointId) ?? throw new BackupException("backup.not-found", "This restore point is gone.");
        var contents = SettingsArchive.Read(Points.ReadZip(pointId));
        return ApplyAsync(contents, PointReason.BeforeRestore, "restore", Label(point.Manifest, locale), importPoints: false);
    }

    /// <summary>M26: puts back the OBS part of a restore point (OBS must be closed). Kopche's own settings are not touched.</summary>
    public ObsBackup.Restored RestoreObs(string pointId)
    {
        var point = Points.Get(pointId) ?? throw new BackupException("backup.not-found", "This restore point is gone.");
        return RestoreObs(SettingsArchive.Read(Points.ReadZip(pointId)));
    }

    public ObsBackup.Restored RestoreObs(ArchiveContents contents) =>
        (Obs ?? throw new BackupException("backup.no-obs", "This backup has no OBS part.")).Restore(contents, _clock.GetUtcNow());

    /// <summary>A backup that holds OBS: a restore point (<see cref="PointId"/>) or a zip file such as the weekly copy (<see cref="Path"/>).</summary>
    public sealed record ObsSource(DateTimeOffset Created, string? PointId, string? Path, int Files, string Label);

    /// <summary>
    /// "Put back OBS" (tray): the newest backup with an OBS part, from the restore points and the zips in
    /// <paramref name="copyFolder"/> (the weekly automatic copy). Null when there is none.
    /// </summary>
    public ObsSource? NewestObs(string? copyFolder, string? locale)
    {
        ObsSource? best = null;
        foreach (var p in Points.All())
            if (p.Manifest.Obs != null)
            {
                best = new ObsSource(p.Manifest.Created, p.Id, null, p.Manifest.Obs.Files, Label(p.Manifest, locale));
                break;   // newest first
            }
        if (copyFolder != null && Directory.Exists(copyFolder))
        {
            IEnumerable<string> zips;
            try { zips = Directory.GetFiles(copyFolder, AutoCopy.FilePrefix + "*.zip"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { zips = []; }
            foreach (var zip in zips)
                if (SettingsArchive.PeekManifest(zip) is { Obs: { } part } m && (best == null || m.Created > best.Created))
                    best = new ObsSource(m.Created, null, zip, part.Files, System.IO.Path.GetFileName(zip));
        }
        return best;
    }

    /// <summary>Puts back the OBS part of what <see cref="NewestObs"/> found (OBS must be closed).</summary>
    public ObsBackup.Restored RestoreObs(ObsSource source) => source.PointId != null
        ? RestoreObs(source.PointId)
        : RestoreObs(SettingsArchive.Read(File.ReadAllBytes(source.Path!)));

    public Task<RestoreDone> ImportAsync(ArchiveContents contents, bool importPoints = true) =>
        ApplyAsync(contents, PointReason.BeforeImport, "import", contents.Manifest.PcName ?? "", importPoints);

    // ---------- M21: Import → "Add to mine" ----------

    /// <summary>The layout and recipes inside a settings file (or this PC's folder), for "Add to mine".</summary>
    public static (JsonObject layout, Dictionary<string, JsonObject> recipes) LayoutOf(IReadOnlyDictionary<string, byte[]> files)
    {
        var layout = files.TryGetValue("layouts/default.json", out var l) && SettingsFiles.Parse(l) is JsonObject lo ? lo : new JsonObject { ["profiles"] = new JsonArray(), ["keys"] = new JsonObject() };
        var recipes = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var (rel, bytes) in files.Where(f => f.Key.StartsWith("recipes/", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase))
            if (SettingsFiles.Parse(bytes)?["recipes"] is JsonObject rs)
                foreach (var (name, def) in rs)
                    if (def is JsonObject o) recipes[name] = o;
        return (layout, recipes);
    }

    /// <summary>What "Add to mine" offers from this file: its tabs and their keys.</summary>
    public static IReadOnlyList<LayoutMerge.TabInfo> OfferTabs(ArchiveContents contents, string? locale)
    {
        var (layout, recipes) = LayoutOf(contents.Files);
        return LayoutMerge.Offer(layout, recipes, locale);
    }

    /// <summary>
    /// Adds the ticked tabs and keys of <paramref name="contents"/> to this PC's layout. A restore point first ("Before
    /// import"), so it can be undone like any import. Nothing of mine is changed or removed.
    /// </summary>
    public async Task<(RestoreDone done, LayoutMerge.Result result)> MergeAsync(ArchiveContents contents, LayoutMerge.Selection selection, string? locale)
    {
        await WriteLock.WaitAsync();
        Interlocked.Exchange(ref _applying, 1);
        RestoreDone done;
        LayoutMerge.Result result;
        try
        {
            var dir = _options.ConfigDir;
            lock (_gate)
            {
                var now = _clock.GetUtcNow();
                SortedDictionary<string, byte[]> current;
                try { current = SettingsFiles.Read(dir); }
                catch (IOException e) { throw new BackupException("backup.locked", $"A settings file is in use by another program, so nothing was changed. ({e.Message})"); }
                var (mine, myRecipes) = LayoutOf(current);
                var (theirs, theirRecipes) = LayoutOf(contents.Files);
                result = LayoutMerge.Merge(mine, myRecipes, theirs, theirRecipes, selection, locale);
                var before = Save(current, PointReason.BeforeImport, contents.Manifest.PcName ?? "", now);
                var json = new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
                try
                {
                    if (result.NewRecipes != null)
                    {
                        var rel = Path.Combine("recipes", $"imported-{now.LocalDateTime:yyyy-MM-dd-HHmmss}.json");
                        Directory.CreateDirectory(Path.Combine(dir, "recipes"));
                        RestorePointStore.WriteAtomic(Path.Combine(dir, rel), System.Text.Encoding.UTF8.GetBytes(result.NewRecipes.ToJsonString(json)));
                    }
                    Directory.CreateDirectory(Path.Combine(dir, "layouts"));
                    RestorePointStore.WriteAtomic(Path.Combine(dir, "layouts", "default.json"), System.Text.Encoding.UTF8.GetBytes(result.Layout.ToJsonString(json)));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new BackupException("backup.write-failed", $"Could not write the settings. ({e.Message})");
                }
                AddImages(contents);
                _baseline = SettingsFiles.Read(dir);
                _sessionStart = null;
                _policy.Reset();
                _quietTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                done = new RestoreDone(_clock.GetUtcNow(), "merge", contents.Manifest.PcName ?? "", before.Id);
            }
            LastRestore = done;
            _log.LogInformation("Settings import (add to mine): {Tabs} tab(s), {Keys} key(s) (undo: point {Undo})", result.AddedTabs.Count, result.AddedKeys, done.UndoPointId);
        }
        finally
        {
            Interlocked.Exchange(ref _applying, 0);
            WriteLock.Release();
        }
        foreach (var r in _reloadables)
            try { r.ReloadFromDisk(); } catch (Exception e) { _log.LogWarning(e, "Reload after import failed in {Part}", r.GetType().Name); }
        Restored?.Invoke(done);
        PointsChanged?.Invoke();
        return (done, result);
    }

    private async Task<RestoreDone> ApplyAsync(ArchiveContents contents, string beforeReason, string kind, string what, bool importPoints)
    {
        await WriteLock.WaitAsync();
        Interlocked.Exchange(ref _applying, 1);
        RestoreDone done;
        try
        {
            var dir = _options.ConfigDir;
            RestorePoint before;
            lock (_gate)
            {
                var now = _clock.GetUtcNow();
                SortedDictionary<string, byte[]> current;
                try { current = SettingsFiles.Read(dir); }
                catch (IOException e) { throw new BackupException("backup.locked", $"A settings file is in use by another program, so nothing was changed. ({e.Message})"); }
                before = Save(current, beforeReason, what, now);
                Swap(contents);
                AddImages(contents);
                _baseline = SettingsFiles.Read(dir);
                _sessionStart = null;
                _policy.Reset();
                _quietTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
            if (importPoints) ImportPoints(contents);
            done = new RestoreDone(_clock.GetUtcNow(), kind, what, before.Id);
            LastRestore = done;
            _log.LogInformation("Settings {Kind}: {What} (undo: point {Undo})", kind, what, before.Id);
        }
        finally
        {
            Interlocked.Exchange(ref _applying, 0);
            WriteLock.Release();
        }
        foreach (var r in _reloadables)
            try { r.ReloadFromDisk(); } catch (Exception e) { _log.LogWarning(e, "Reload after restore failed in {Part}", r.GetType().Name); }
        Restored?.Invoke(done);
        PointsChanged?.Invoke();
        return done;
    }

    /// <summary>
    /// Puts the zip's files in place as one step: every new file is written next to the folder first (a full disk or
    /// a locked file stops here, nothing changed); then the old files are moved aside and the new ones moved in; any
    /// failure moves the old ones back. Settings files the zip doesn't have (an extra recipe file) are removed.
    /// </summary>
    private void Swap(ArchiveContents contents)
    {
        var dir = _options.ConfigDir;
        var stage = Path.Combine(dir, ".restore-new");
        var old = Path.Combine(dir, ".restore-old");
        TryDeleteDir(stage);
        TryDeleteDir(old);
        var wanted = new SortedDictionary<string, byte[]>(contents.Files, StringComparer.OrdinalIgnoreCase);
        var settingsPath = Path.Combine(dir, "settings.json");
        wanted["settings.json"] = SettingsFiles.MergeForThisPc(
            wanted.GetValueOrDefault("settings.json"), File.Exists(settingsPath) ? SettingsFiles.ReadShared(settingsPath) : null);
        var existing = SettingsFiles.Read(dir).Keys.ToList();
        try
        {
            foreach (var (rel, bytes) in wanted)
            {
                var p = Path.Combine(stage, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                File.WriteAllBytes(p, bytes);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDeleteDir(stage);
            throw new BackupException("backup.write-failed", $"Could not write the settings (is the disk full?). Nothing was changed. ({e.Message})");
        }

        var movedAside = new List<string>();
        var placed = new List<string>();
        try
        {
            foreach (var rel in existing.Union(wanted.Keys, StringComparer.OrdinalIgnoreCase))
            {
                var target = Path.Combine(dir, rel);
                if (File.Exists(target))
                {
                    var aside = Path.Combine(old, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(aside)!);
                    Retry(() => File.Move(target, aside));
                    movedAside.Add(rel);
                }
                if (wanted.ContainsKey(rel))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    Retry(() => File.Move(Path.Combine(stage, rel), target));
                    placed.Add(rel);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning("Restore failed half-way, putting the old files back: {Msg}", e.Message);
            foreach (var rel in placed) TryDelete(Path.Combine(dir, rel));
            foreach (var rel in movedAside)
                try { File.Move(Path.Combine(old, rel), Path.Combine(dir, rel), overwrite: true); }
                catch (Exception ex) { _log.LogError("Could not put back {File}: {Msg}", rel, ex.Message); }
            TryDeleteDir(stage);
            throw new BackupException("backup.locked", $"A settings file is in use by another program, so nothing was changed. Close it and try again. ({e.Message})");
        }
        TryDeleteDir(stage);
        TryDeleteDir(old);
    }

    private void AddImages(ArchiveContents contents)
    {
        if (contents.Images.Count == 0) return;
        var images = Path.Combine(_options.ConfigDir, "images");
        Directory.CreateDirectory(images);
        foreach (var (rel, bytes) in contents.Images)
        {
            var path = Path.Combine(_options.ConfigDir, rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(path)) continue;
            try { RestorePointStore.WriteAtomic(path, bytes); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log.LogWarning("Picture {File} not copied: {Msg}", rel, e.Message); }
        }
    }

    /// <summary>Restore points that came in an export join the list, marked "from other PC" when another PC made them.</summary>
    private void ImportPoints(ArchiveContents contents)
    {
        var have = Points.All().Select(p => (p.Manifest.Created, p.Manifest.PcId)).ToHashSet();
        foreach (var (id, zip) in contents.Points)
        {
            try
            {
                var c = SettingsArchive.Read(zip);
                var m = c.Manifest;
                if (have.Contains((m.Created, m.PcId))) continue; // imported before
                m = m with { FromOtherPc = m.FromOtherPc || (m.PcId != null && m.PcId != _options.AgentId) || m.PcId == null };
                Points.Add(m, SettingsArchive.Write(m, c.Files));
                AddImages(c);
            }
            catch (BackupException e) { _log.LogWarning("Restore point {Id} in the import skipped: {Msg}", id, e.Message); }
        }
    }

    private static void Retry(Action a)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { a(); return; }
            catch (IOException) when (attempt < 15) { Thread.Sleep(30 * attempt); }
            catch (UnauthorizedAccessException) when (attempt < 15) { Thread.Sleep(30 * attempt); }
        }
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch (Exception) { /* best effort */ } }
    private static void TryDeleteDir(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch (Exception) { /* best effort */ } }

    // ---------- texts ----------

    /// <summary>The label people see: their name, or one made from the reason in their language.</summary>
    public static string Label(BackupManifest m, string? locale)
    {
        if (m.Name != null) return m.Name;
        string T((string en, string bg, string ru) t) => Lang.Pick(locale, t);
        var where = Where(m.Detail, locale);
        return m.Reason switch
        {
            PointReason.Manual => T(("Saved by hand", "Запазена ръчно", "Сохранена вручную")),
            PointReason.BeforeEdit => T(("Before editing", "Преди промени", "Перед изменениями")) + (where != null ? " · " + where : ""),
            PointReason.DuringEdit => T(("While editing", "По време на промени", "Во время изменений")) + (where != null ? " · " + where : ""),
            PointReason.Auto => int.TryParse(m.Detail, out var n) && n > 0
                ? T(("Auto", "Автоматично", "Автоматически")) + " · " + Lang.Pick(locale, n == 1 ? ("1 key changed", "1 променен бутон", "изменена 1 кнопка") : ($"{n} keys changed", $"{n} променени бутона", $"изменено кнопок: {n}"))
                : T(("Auto · settings changed", "Автоматично · променени настройки", "Автоматически · изменены настройки")),
            PointReason.BeforeImport => T(("Before import", "Преди внасяне", "Перед импортом")),
            PointReason.BeforeRestore => T(("Before restore", "Преди връщане", "Перед восстановлением")) + (m.Detail is { Length: > 0 } d ? " · " + d : ""),
            _ => T(("Older restore point", "По-стара точка", "Старая точка восстановления")),
        };
    }

    private static string? Where(string? detail, string? locale)
    {
        if (detail == null) return null;
        if (detail.StartsWith("tab:")) return Lang.Pick(locale, ($"{detail[4..]} tab", $"раздел {detail[4..]}", $"вкладка {detail[4..]}"));
        if (detail == "section:obs.scenes") return Lang.Pick(locale, ("OBS scenes", "OBS сцени", "Сцены OBS"));
        if (detail == "section:obs.sources") return Lang.Pick(locale, ("OBS sources", "OBS източници", "Источники OBS"));
        if (detail == "section:settings") return Lang.Pick(locale, ("Settings", "Настройки", "Настройки"));
        if (detail.StartsWith("file:")) return detail[5..];
        if (detail.StartsWith("files:")) return Lang.Pick(locale, ($"{detail[6..]} files", $"{detail[6..]} файла", $"файлов: {detail[6..]}"));
        return detail;
    }

    /// <summary>"What is inside" for Import (in the person's language).</summary>
    public static string Describe(ArchiveContents c, string? locale)
    {
        var from = c.Manifest.PcName is { Length: > 0 } pc ? pc : "?";
        var when = c.Manifest.Created.LocalDateTime.ToString("g", System.Globalization.CultureInfo.GetCultureInfo(Lang.Code(locale)));
        var obs = !ObsBackup.Has(c) ? "" : Lang.Pick(locale, ($"\nOBS scenes and settings: yes ({c.Obs.Count} files; put back separately, with OBS closed)",
            $"\nСцени и настройки на OBS: да ({c.Obs.Count} файла; връщат се отделно, при затворен OBS)",
            $"\nСцены и настройки OBS: да (файлов: {c.Obs.Count}; возвращаются отдельно, при закрытом OBS)"));
        return obs.Length == 0 ? DescribeKopche(c, locale, from, when) : DescribeKopche(c, locale, from, when) + obs;
    }

    private static string DescribeKopche(ArchiveContents c, string? locale, string from, string when)
    {
        var (tabs, keys, recipes) = SettingsFiles.Count(c.Files);
        return Lang.Pick(locale, (
            $"From: {from}, {when}\nTabs: {tabs} · keys: {keys} · recipe files: {recipes} · pictures: {c.Images.Count} · restore points: {c.Points.Count}",
            $"От: {from}, {when}\nРаздели: {tabs} · бутони: {keys} · файлове с рецепти: {recipes} · картинки: {c.Images.Count} · точки за връщане: {c.Points.Count}",
            $"С: {from}, {when}\nВкладки: {tabs} · кнопки: {keys} · файлы рецептов: {recipes} · картинки: {c.Images.Count} · точки восстановления: {c.Points.Count}"));
    }

    private static readonly Dictionary<string, (string en, string bg, string ru)> Errors = new()
    {
        ["backup.obs-running"] = ("Close OBS first, then try again: OBS writes its files when it quits.",
            "Първо затворете OBS, после опитайте пак: OBS записва файловете си, когато се затваря.",
            "Сначала закройте OBS, потом попробуйте снова: OBS записывает свои файлы, когда закрывается."),
        ["backup.no-folder"] = ("This folder does not exist.", "Тази папка не съществува.", "Такой папки нет."),
        ["backup.no-obs"] = ("This backup has no OBS part.", "В това копие няма част за OBS.", "В этой копии нет части для OBS."),
        ["backup.broken"] = ("This file is not a Kopche settings file, or it is damaged. Nothing was changed.", "Този файл не е файл с настройки на Kopche или е повреден. Нищо не е променено.", "Это не файл настроек Kopche, или он повреждён. Ничего не изменено."),
        ["backup.newer"] = ("This file was made by a newer Kopche. Update Kopche on this PC, then try again. Nothing was changed.", "Файлът е направен от по-нов Kopche. Обновете Kopche на този компютър и опитайте пак. Нищо не е променено.", "Файл сделан более новой версией Kopche. Обновите Kopche на этом компьютере и попробуйте снова. Ничего не изменено."),
        ["backup.write-failed"] = ("Could not write the settings (is the disk full?). Nothing was changed.", "Настройките не могат да се запишат (пълен ли е дискът?). Нищо не е променено.", "Не удалось записать настройки (диск заполнен?). Ничего не изменено."),
        ["backup.locked"] = ("A settings file is open in another program. Close it and try again. Nothing was changed.", "Файл с настройки е отворен в друга програма. Затворете я и опитайте пак. Нищо не е променено.", "Файл настроек открыт в другой программе. Закройте её и попробуйте снова. Ничего не изменено."),
        ["backup.not-found"] = ("This restore point is gone.", "Тази точка за връщане вече я няма.", "Этой точки восстановления больше нет."),
        ["backup.nothing"] = ("Tick at least one tab.", "Отметнете поне един раздел.", "Отметьте хотя бы одну вкладку."),
    };

    /// <summary>A clear message for a refused zip or a failed restore, in the person's language.</summary>
    public static string ErrorText(BackupException e, string? locale) => Errors.TryGetValue(e.Code, out var t) ? Lang.Pick(locale, t) : e.Message;

    /// <summary>The list for the editors.</summary>
    public JsonArray List(string? locale) => new(Points.All().Select(p => (JsonNode)new JsonObject
    {
        ["id"] = p.Id,
        ["created"] = p.Manifest.Created.ToString("O"),
        ["label"] = Label(p.Manifest, locale),
        ["reason"] = p.Manifest.Reason,
        ["named"] = p.Manifest.Name != null,
        ["kept"] = p.Manifest.Kept,
        ["fromOtherPc"] = p.Manifest.FromOtherPc,
        ["pc"] = p.Manifest.PcName,
        ["version"] = p.Manifest.KopcheVersion,
        ["obs"] = p.Manifest.Obs != null,
    }).ToArray());

    /// <summary>On quit: an open editing session gets its finished point now (not lost with the timer).</summary>
    public void Dispose()
    {
        foreach (var w in _watchers) w.Dispose();
        _debounce.Dispose();
        _quietTimer.Dispose();
        SafeScan(); // a change from the last second, not seen yet
        try
        {
            lock (_gate)
            {
                if (!_started || !_policy.InSession) return;
                var current = SettingsFiles.Read(_options.ConfigDir);
                var start = _sessionStart ?? _baseline;
                if (SettingsFiles.Fingerprint(current) != SettingsFiles.Fingerprint(start))
                    Save(current, PointReason.Auto, SettingsFiles.KeysChanged(start, current).ToString(), _clock.GetUtcNow());
                _policy.Reset();
            }
        }
        catch (Exception e) { _log.LogWarning("Finished-editing point on quit failed: {Msg}", e.Message); }
    }
}
