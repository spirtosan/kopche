using System.Text.Json;
using Kopche.Core.Config;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Backup;

/// <summary>
/// "Automatic backup copy" (M16 part 3): once a week an export (keys, settings, pictures; no secrets, no paired phones,
/// no restore points) goes to a folder the person chose — e.g. a OneDrive or Google Drive folder, so it reaches the
/// cloud. The last <see cref="Keep"/> copies stay. A missing folder (drive not plugged in, cloud app not signed in) is
/// skipped and tried again every hour; after two weeks without a copy the tray says so once. Never blocks start-up.
/// The choice lives in <c>auto-copy.json</c>: this PC only (not in exports or restore points).
/// </summary>
public sealed class AutoCopy : IDisposable
{
    public const int Keep = 8;
    public static readonly TimeSpan Every = TimeSpan.FromDays(7);
    public static readonly TimeSpan WarnAfter = TimeSpan.FromDays(14);
    public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(1);
    public static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(2);
    public const string FilePrefix = "Kopche backup ";

    public sealed record State(string? Folder, DateTimeOffset? Since, DateTimeOffset? LastCopy, DateTimeOffset? LastTry, DateTimeOffset? WarnedAt, string? LastFile);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly BackupService _backups;
    private readonly TimeProvider _time;
    private readonly ILogger _log;
    private readonly string _file;
    private readonly Lock _gate = new();
    private State _state;
    private ITimer? _timer;
    private int _busy;

    /// <summary>Two weeks without a copy because the folder was not there: (folder). Raised once a week at most.</summary>
    public event Action<string>? Missed;
    /// <summary>A copy was written: (file path).</summary>
    public event Action<string>? Copied;

    public AutoCopy(BackupService backups, AgentOptions options, ILogger<AutoCopy> log, TimeProvider? time = null)
    {
        _backups = backups;
        _time = time ?? TimeProvider.System;
        _log = log;
        _file = Path.Combine(options.ConfigDir, "auto-copy.json");
        _state = Load();
    }

    public State Current { get { lock (_gate) return _state; } }
    public string? Folder => Current.Folder;

    /// <summary>Starts the hourly check (the first one two minutes after start: start-up stays quick).</summary>
    public void Start() => _timer ??= _time.CreateTimer(_ => Check(), null, FirstCheck, CheckEvery);

    /// <summary>Turns it on (a folder) or off (null). On: a copy is made now when one is due.</summary>
    public void SetFolder(string? folder)
    {
        lock (_gate)
            _state = folder == null ? _state with { Folder = null, WarnedAt = null }
                : _state with { Folder = folder, Since = _time.GetUtcNow(), WarnedAt = null, LastCopy = _state.Folder == folder ? _state.LastCopy : null };
        Save();
        if (folder != null) Check();
    }

    /// <summary>One check: a copy if a week has passed since the last one and the folder is there.</summary>
    public string? Check()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return null;
        try
        {
            var s = Current;
            var now = _time.GetUtcNow();
            if (s.Folder == null) return null;
            if (s.LastCopy is { } last && now - last < Every) return null;
            lock (_gate) _state = _state with { LastTry = now };
            if (!Directory.Exists(s.Folder))
            {
                _log.LogInformation("Automatic backup copy: folder {Folder} is not there now; trying again later", s.Folder);
                var from = s.LastCopy ?? s.Since ?? now;
                if (now - from >= WarnAfter && (s.WarnedAt is not { } w || now - w >= Every))
                {
                    lock (_gate) _state = _state with { WarnedAt = now };
                    Save();
                    Missed?.Invoke(s.Folder);
                }
                else Save();
                return null;
            }
            var path = Path.Combine(s.Folder, FileName(_time.GetLocalNow()));
            try
            {
                RestorePointStore.WriteAtomic(path, _backups.Export(includePoints: false));
                CleanUp(s.Folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.LogWarning("Automatic backup copy to {Folder} failed: {Msg}; trying again later", s.Folder, e.Message);
                Save();
                return null;
            }
            lock (_gate) _state = _state with { LastCopy = now, WarnedAt = null, LastFile = Path.GetFileName(path) };
            Save();
            _log.LogInformation("Automatic backup copy written: {Path}", path);
            Copied?.Invoke(path);
            return path;
        }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    public static string FileName(DateTimeOffset localNow) => $"{FilePrefix}{localNow:yyyy-MM-dd HHmm}.zip";

    /// <summary>Only Kopche's own copies are counted and removed; anything else in the folder is left alone.</summary>
    public static void CleanUp(string folder)
    {
        var mine = Directory.GetFiles(folder, FilePrefix + "*.zip").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToList();
        foreach (var old in mine.Skip(Keep))
            try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Cloud folders on this PC to suggest (OneDrive, Google Drive), with a "Kopche backups" folder inside. Only
    /// names of folders that exist are returned; nothing is created.
    /// </summary>
    public static IReadOnlyList<(string name, string folder)> Suggestions()
    {
        var list = new List<(string, string)>();
        foreach (var v in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            if (Environment.GetEnvironmentVariable(v) is { Length: > 0 } od && Directory.Exists(od) && list.All(l => l.Item2 != Path.Combine(od, "Kopche backups")))
                list.Add(("OneDrive", Path.Combine(od, "Kopche backups")));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var google = new List<string> { Path.Combine(home, "Google Drive", "My Drive"), Path.Combine(home, "My Drive"), Path.Combine(home, "Google Drive") };
        // Google Drive for desktop shows up as its own drive letter with "My Drive" in it.
        foreach (var d in DriveInfo.GetDrives())
            if (d.DriveType == DriveType.Fixed && d.Name is not ("C:\\" or "D:\\") && d.IsReady && d.VolumeLabel.Contains("Google", StringComparison.OrdinalIgnoreCase))
                google.Insert(0, Path.Combine(d.Name, "My Drive"));
        if (google.FirstOrDefault(Directory.Exists) is { } g) list.Add(("Google Drive", Path.Combine(g, "Kopche backups")));
        return list;
    }

    private State Load()
    {
        try
        {
            if (File.Exists(_file)) return JsonSerializer.Deserialize<State>(File.ReadAllText(_file), Json) ?? Empty;
        }
        catch (Exception e) when (e is JsonException or IOException) { _log.LogWarning("auto-copy.json unreadable: {Msg}", e.Message); }
        return Empty;
    }

    private static State Empty => new(null, null, null, null, null, null);

    private void Save()
    {
        State s;
        lock (_gate) s = _state;
        try
        {
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json));
            File.Move(tmp, _file, overwrite: true);
        }
        catch (IOException e) { _log.LogWarning("Could not save auto-copy.json: {Msg}", e.Message); }
    }

    public void Dispose() => _timer?.Dispose();
}
