using System.Runtime.InteropServices;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;
using Windows.Media.Control;

namespace Kopche.Platform.Windows;

/// <summary>
/// Now playing + transport controls through the Windows media session (GSMTC), event-driven.
/// Kopche picks the session itself instead of trusting Windows' "current" one, which jumps to any app that
/// made a sound (e.g. a launcher): a playing app with a title wins; otherwise the last chosen app is kept.
/// Falls back to the global media keys when no app has a session (they are global, never typed into a game).
/// </summary>
public sealed class MediaService : IMediaService
{
    private sealed class Entry(GlobalSystemMediaTransportControlsSession session)
    {
        public GlobalSystemMediaTransportControlsSession Session { get; } = session;
        public NowPlaying? Info;
        public byte[]? Art;
    }

    private readonly ILogger _log;
    private readonly GlobalSystemMediaTransportControlsSessionManager? _manager;
    private readonly Lock _gate = new();
    private Dictionary<string, Entry> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private string? _chosen;
    private NowPlaying? _current;
    private bool _disposed;

    public event Action? Changed;

    private MediaService(GlobalSystemMediaTransportControlsSessionManager? manager, ILogger log)
    {
        _manager = manager;
        _log = log;
        if (manager != null)
        {
            manager.SessionsChanged += (_, _) => Rebind();
            manager.CurrentSessionChanged += (_, _) => _ = ChooseAsync();
            Rebind();
        }
    }

    public static MediaService Create(ILogger<MediaService> log)
    {
        GlobalSystemMediaTransportControlsSessionManager? manager = null;
        try { manager = GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().GetAwaiter().GetResult(); }
        catch (Exception e) { log.LogWarning("Media session API not available, media keys only: {Msg}", e.Message); }
        return new MediaService(manager, log);
    }

    public NowPlaying? Current { get { lock (_gate) return _current; } }

    /// <summary>Follows the list of media sessions (apps that registered as players).</summary>
    private void Rebind()
    {
        if (_manager == null || _disposed) return;
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> list;
        try { list = _manager.GetSessions(); }
        catch (Exception e) { _log.LogDebug("Media sessions read failed: {Msg}", e.Message); return; }
        var fresh = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            foreach (var s in list)
            {
                var id = s.SourceAppUserModelId;
                if (fresh.ContainsKey(id)) continue;
                if (_sessions.TryGetValue(id, out var old)) { fresh[id] = old; continue; }
                var e = new Entry(s);
                s.PlaybackInfoChanged += OnSessionChanged;
                s.MediaPropertiesChanged += OnSessionChanged;
                fresh[id] = e;
            }
            foreach (var (id, e) in _sessions)
                if (!fresh.ContainsKey(id)) { e.Session.PlaybackInfoChanged -= OnSessionChanged; e.Session.MediaPropertiesChanged -= OnSessionChanged; }
            _sessions = fresh;
        }
        _ = RefreshAllAsync();
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession s, object e) => _ = RefreshAsync(s.SourceAppUserModelId);

    private async Task RefreshAllAsync()
    {
        string[] ids;
        lock (_gate) ids = [.. _sessions.Keys];
        foreach (var id in ids) await ReadAsync(id);
        await ChooseAsync();
    }

    private async Task RefreshAsync(string id)
    {
        await ReadAsync(id);
        await ChooseAsync();
    }

    private async Task ReadAsync(string id)
    {
        Entry? e;
        lock (_gate) e = _sessions.GetValueOrDefault(id);
        if (e == null) return;
        try
        {
            var playing = e.Session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            string? title = null, artist = null;
            byte[]? art = null;
            try
            {
                var p = await e.Session.TryGetMediaPropertiesAsync();
                title = string.IsNullOrWhiteSpace(p?.Title) ? null : p.Title;
                artist = string.IsNullOrWhiteSpace(p?.Artist) ? null : p.Artist;
                art = await ReadArtAsync(p?.Thumbnail);
            }
            catch { /* some players refuse properties while switching tracks */ }
            var hash = art != null ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(art)).ToLowerInvariant() : null;
            lock (_gate) (e.Info, e.Art) = (new NowPlaying(playing, title, artist, id, hash), art);
        }
        catch (Exception ex) { _log.LogDebug("Media session read failed: {Msg}", ex.Message); }
    }


    /// <summary>The album art as PNG/JPEG bytes (other formats and anything over 1 MB are skipped).</summary>
    private static async Task<byte[]?> ReadArtAsync(global::Windows.Storage.Streams.IRandomAccessStreamReference? thumb)
    {
        if (thumb == null) return null;
        using var s = await thumb.OpenReadAsync();
        if (s.Size is 0 or > 1_000_000) return null;
        using var ms = new MemoryStream();
        await System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(s).CopyToAsync(ms);
        var bytes = ms.ToArray();
        return bytes is [0x89, 0x50, 0x4E, 0x47, ..] or [0xFF, 0xD8, 0xFF, ..] ? bytes : null;
    }

    public byte[]? Art(string hash)
    {
        lock (_gate) return _sessions.Values.FirstOrDefault(e => e.Info?.ArtHash == hash)?.Art;
    }

    /// <summary>Picks the session the keys control (see class summary) and raises Changed if what is shown changed.</summary>
    private Task ChooseAsync()
    {
        if (_disposed) return Task.CompletedTask;
        string? windowsCurrent = null;
        try { windowsCurrent = _manager?.GetCurrentSession()?.SourceAppUserModelId; } catch { }
        bool changed;
        lock (_gate)
        {
            var entries = _sessions.Values.Where(e => e.Info != null).ToList();
            static bool Playing(Entry e) => e.Info!.Playing && e.Info.Title != null;
            string? pick;
            if (_chosen != null && _sessions.TryGetValue(_chosen, out var kept) && kept.Info != null && Playing(kept)) pick = _chosen;
            else if (entries.FirstOrDefault(e => Playing(e) && e.Info!.App == windowsCurrent) is { } wp) pick = wp.Info!.App;
            else if (entries.FirstOrDefault(Playing) is { } p) pick = p.Info!.App;
            else if (_chosen != null && _sessions.ContainsKey(_chosen)) pick = _chosen;
            else if (entries.FirstOrDefault(e => e.Info!.Title != null && e.Info.App == windowsCurrent) is { } wt) pick = wt.Info!.App;
            else if (entries.FirstOrDefault(e => e.Info!.Title != null) is { } t) pick = t.Info!.App;
            else pick = windowsCurrent != null && _sessions.ContainsKey(windowsCurrent) ? windowsCurrent : null;

            if (pick != _chosen) _log.LogInformation("Media keys now control {App}", pick ?? "(no player)");
            _chosen = pick;
            var now = pick != null ? _sessions[pick].Info : null;
            changed = now != _current;
            _current = now;
        }
        if (changed) Changed?.Invoke();
        return Task.CompletedTask;
    }

    public async Task SendAsync(MediaCommand command, CancellationToken ct)
    {
        GlobalSystemMediaTransportControlsSession? s;
        lock (_gate) s = _chosen != null && _sessions.TryGetValue(_chosen, out var e) ? e.Session : null;
        var ok = false;
        if (s != null)
        {
            try
            {
                ok = command switch
                {
                    MediaCommand.PlayPause => await s.TryTogglePlayPauseAsync(),
                    MediaCommand.Next => await s.TrySkipNextAsync(),
                    MediaCommand.Previous => await s.TrySkipPreviousAsync(),
                    _ => await s.TryStopAsync(),
                };
            }
            catch (Exception e) { _log.LogDebug("Media session command failed: {Msg}", e.Message); }
        }
        if (!ok) MediaKey(command);
    }

    // ---------- media key fallback ----------

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    private static void MediaKey(MediaCommand c)
    {
        byte vk = c switch { MediaCommand.PlayPause => 0xB3, MediaCommand.Next => 0xB0, MediaCommand.Previous => 0xB1, _ => 0xB2 };
        const uint extended = 0x1, up = 0x2;
        keybd_event(vk, 0, extended, UIntPtr.Zero);
        keybd_event(vk, 0, extended | up, UIntPtr.Zero);
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_gate)
            foreach (var e in _sessions.Values)
            {
                e.Session.PlaybackInfoChanged -= OnSessionChanged;
                e.Session.MediaPropertiesChanged -= OnSessionChanged;
            }
    }
}
