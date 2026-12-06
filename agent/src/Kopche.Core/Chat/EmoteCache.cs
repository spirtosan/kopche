using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Kopche.Core.Chat;

/// <summary>
/// Twitch emote pictures for the chat tab (M27): fetched once from Twitch's picture server by the PC and kept in
/// <c>cache\emotes</c> (not part of backups), so phones on a USB cable without internet still see them. Only
/// Twitch emote ids are accepted; a picture that can't be fetched is not asked for again for 10 minutes.
/// </summary>
public sealed class EmoteCache(string folder, HttpClient? http = null)
{
    public static string Url(string id) => $"https://static-cdn.jtvnw.net/emoticons/v2/{id}/static/dark/2.0";
    private const int MaxBytes = 512 * 1024;

    private readonly HttpClient _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _fetching = new();
    private readonly ConcurrentDictionary<string, DateTime> _failed = new();

    public static bool ValidId(string id) => Regex.IsMatch(id, "^[A-Za-z0-9_]{1,64}$");

    /// <summary>The picture's file on this PC, or null (not an emote id, or Twitch didn't give it).</summary>
    public async Task<string?> GetAsync(string id, CancellationToken ct = default)
    {
        if (!ValidId(id)) return null;
        var path = Path.Combine(folder, id + ".png");
        if (File.Exists(path)) return path;
        if (_failed.TryGetValue(id, out var when) && DateTime.UtcNow - when < TimeSpan.FromMinutes(10)) return null;
        var task = _fetching.GetOrAdd(id, _ => new Lazy<Task<string?>>(() => FetchAsync(id, path))).Value;
        try { return await task.WaitAsync(ct); }
        finally { if (task.IsCompleted) _fetching.TryRemove(id, out _); }
    }

    private async Task<string?> FetchAsync(string id, string path)
    {
        try
        {
            using var r = await _http.GetAsync(Url(id), HttpCompletionOption.ResponseHeadersRead);
            if (!r.IsSuccessStatusCode || r.Content.Headers.ContentLength > MaxBytes) { _failed[id] = DateTime.UtcNow; return null; }
            var bytes = await r.Content.ReadAsByteArrayAsync();
            if (bytes.Length is 0 or > MaxBytes) { _failed[id] = DateTime.UtcNow; return null; }
            Directory.CreateDirectory(folder);
            var tmp = path + ".tmp";
            await File.WriteAllBytesAsync(tmp, bytes);
            File.Move(tmp, path, overwrite: true);
            return path;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            _failed[id] = DateTime.UtcNow;
            return null;
        }
    }
}

/// <summary>Twitch chat lines made up for tests, the e2e run and the guide pictures.</summary>
public static class TestLines
{
    private static int _n;

    public static string Message(string user, string text, string? color = null, string? emotes = null, bool me = false, string? id = null)
    {
        var login = new string(user.ToLowerInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c == '_').ToArray());
        if (login.Length == 0) login = "viewer";
        static string Esc(string s) => s.Replace("\\", "\\\\").Replace(";", "\\:").Replace(" ", "\\s");
        var tags = $"@color={color ?? ""};display-name={Esc(user)};emotes={emotes ?? ""};id={id ?? "t-" + Interlocked.Increment(ref _n)};tmi-sent-ts={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
        var body = me ? $"\u0001ACTION {text}\u0001" : text;
        return $"{tags} :{login}!{login}@{login}.tmi.twitch.tv PRIVMSG #test :{body}";
    }
}
