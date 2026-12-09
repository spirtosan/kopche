using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Config;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Twitch;

/// <summary>
/// M29: Twitch stream info (category, title, language, tags) through the Twitch API.
/// <para>
/// Login: the device code flow (no browser window of Kopche's own, no password typed into Kopche): Kopche shows a code,
/// the person types it at twitch.tv/activate and presses Authorize. Scope <c>channel:manage:broadcast</c> only.
/// Needs a Twitch app's Client ID (each person registers their own at dev.twitch.tv: Public client, redirect
/// http://localhost); it is not a secret, but it is set on this PC, not shipped.
/// </para>
/// <para>
/// Everything lives in <c>twitch.json</c> in the settings folder: this PC only, never in restore points or exports
/// (backups carry a fixed list of files). The tokens in it are encrypted for this Windows user (DPAPI); after a
/// reinstall you log in again. Twitch's refresh tokens for public clients can be used once: each refresh stores the new one.
/// </para>
/// State: the channel's info is read when logged in, every minute and right after a change (truth rule: the key shows
/// what Twitch says, not what Kopche last sent).
/// </summary>
public sealed class TwitchService : IDisposable
{
    public const string Scope = "channel:manage:broadcast";
    public static readonly TimeSpan PollEvery = TimeSpan.FromMinutes(1);

    /// <summary>The channel as Twitch reports it.</summary>
    public sealed record ChannelInfo(string? GameId, string? GameName, string? Title, string? Language, IReadOnlyList<string> Tags);

    /// <summary>A login in progress: the code to type and where.</summary>
    public sealed record DeviceCode(string UserCode, string Uri, DateTimeOffset Expires);

    private sealed record Stored(string? ClientId, string? Tokens, string? UserId, string? Login);
    private sealed record Tokens(string Access, string Refresh, DateTimeOffset Expires);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string _file;
    private readonly ILogger _log;
    private readonly HttpClient _http;
    private readonly string _authBase, _apiBase;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private Stored _stored;
    private Tokens? _tokens;
    private DeviceCode? _pending;
    private string? _error;
    private ChannelInfo? _info;
    private ITimer? _poll;

    /// <summary>Login state or channel info changed.</summary>
    public event Action? Changed;

    public TwitchService(AgentOptions options, ILogger<TwitchService> log, HttpClient? http = null, TimeProvider? time = null,
        string authBase = "https://id.twitch.tv", string apiBase = "https://api.twitch.tv")
    {
        _file = Path.Combine(options.ConfigDir, "twitch.json");
        _log = log;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _time = time ?? TimeProvider.System;
        _authBase = Environment.GetEnvironmentVariable("KOPCHE_TWITCH_AUTH") ?? authBase; // tests: a fake Twitch
        _apiBase = Environment.GetEnvironmentVariable("KOPCHE_TWITCH_API") ?? apiBase;
        _stored = Load();
        _tokens = Decrypt(_stored.Tokens);
    }

    /// <summary>Starts reading the channel info every minute (the agent calls this once).</summary>
    public void Start() => _poll ??= _time.CreateTimer(_ => _ = RefreshInfoAsync(), null, TimeSpan.FromSeconds(3), PollEvery);

    public string? ClientId { get { lock (_gate) return _stored.ClientId; } }
    public string? Login { get { lock (_gate) return _tokens != null ? _stored.Login : null; } }
    public bool LoggedIn { get { lock (_gate) return _tokens != null && _stored.UserId != null; } }
    public DeviceCode? Pending { get { lock (_gate) return _pending is { } p && p.Expires > _time.GetUtcNow() ? p : null; } }
    public string? LastError { get { lock (_gate) return _error; } }
    public ChannelInfo? Info { get { lock (_gate) return _info; } }

    // ---------- settings ----------

    /// <summary>Sets the Client ID (a new one logs out: tokens belong to an app).</summary>
    public void SetClientId(string? clientId)
    {
        clientId = string.IsNullOrWhiteSpace(clientId) ? null : clientId.Trim();
        if (clientId != null && (clientId.Length is < 10 or > 64 || !clientId.All(char.IsAsciiLetterOrDigit)))
            throw new ActionException("twitch.bad-client-id", "A Twitch Client ID has only letters and numbers (about 30 of them)");
        lock (_gate)
        {
            if (clientId == _stored.ClientId) return;
            _stored = new Stored(clientId, null, null, null);
            _tokens = null;
            _info = null;
            _pending = null;
        }
        Save();
        Changed?.Invoke();
    }

    public void Logout()
    {
        lock (_gate)
        {
            _stored = _stored with { Tokens = null, UserId = null, Login = null };
            _tokens = null;
            _info = null;
            _pending = null;
        }
        Save();
        _log.LogInformation("Twitch: logged out");
        Changed?.Invoke();
    }

    // ---------- login (device code flow) ----------

    /// <summary>Asks Twitch for a code, then waits in the background until the person authorizes it (or it runs out).</summary>
    public async Task<DeviceCode> StartLoginAsync(CancellationToken ct)
    {
        var clientId = ClientId ?? throw new ActionException("twitch.no-client-id", "Set the Twitch Client ID first (PC editor → Settings → Twitch)");
        var answer = await PostFormAsync("/oauth2/device", new() { ["client_id"] = clientId, ["scopes"] = Scope }, ct);
        var code = new DeviceCode(answer["user_code"]!.GetValue<string>(), answer["verification_uri"]!.GetValue<string>(),
            _time.GetUtcNow().AddSeconds(answer["expires_in"]?.GetValue<int>() ?? 1800));
        var deviceCode = answer["device_code"]!.GetValue<string>();
        var interval = TimeSpan.FromSeconds(Math.Max(1, answer["interval"]?.GetValue<int>() ?? 5));
        lock (_gate) { _pending = code; _error = null; }
        Changed?.Invoke();
        _ = Task.Run(() => WaitForLoginAsync(clientId, deviceCode, code, interval));
        return code;
    }

    private async Task WaitForLoginAsync(string clientId, string deviceCode, DeviceCode code, TimeSpan interval)
    {
        try
        {
            while (_time.GetUtcNow() < code.Expires && !_stop.IsCancellationRequested)
            {
                await Task.Delay(interval, _stop.Token);
                lock (_gate) if (_pending != code) return; // a newer login started, or logged out
                var r = await SendFormAsync("/oauth2/token", new()
                {
                    ["client_id"] = clientId, ["scopes"] = Scope, ["device_code"] = deviceCode,
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                }, _stop.Token);
                if (r.ok)
                {
                    var tokens = ReadTokens(r.body);
                    var user = await GetUserAsync(clientId, tokens.Access, _stop.Token);
                    lock (_gate)
                    {
                        _tokens = tokens;
                        _stored = _stored with { Tokens = Encrypt(tokens), UserId = user.id, Login = user.login };
                        _pending = null;
                        _error = null;
                    }
                    Save();
                    _log.LogInformation("Twitch: logged in as {Login}", user.login);
                    Changed?.Invoke();
                    await RefreshInfoAsync();
                    return;
                }
                var message = r.body?["message"]?.GetValue<string>() ?? "";
                if (message.Contains("authorization_pending", StringComparison.OrdinalIgnoreCase)) continue;
                if (message.Contains("slow_down", StringComparison.OrdinalIgnoreCase)) { interval += TimeSpan.FromSeconds(5); continue; }
                lock (_gate) { if (_pending == code) _pending = null; _error = message.Length > 0 ? message : "login refused"; }
                _log.LogInformation("Twitch login stopped: {Msg}", message);
                Changed?.Invoke();
                return;
            }
            lock (_gate) { if (_pending == code) { _pending = null; _error = "the code ran out: start again"; } }
            Changed?.Invoke();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is HttpRequestException or JsonException or ActionException)
        {
            lock (_gate) { if (_pending == code) _pending = null; _error = e.Message; }
            Changed?.Invoke();
        }
    }

    private async Task<(string id, string login)> GetUserAsync(string clientId, string access, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, _apiBase + "/helix/users");
        req.Headers.Add("Client-Id", clientId);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        using var res = await _http.SendAsync(req, ct);
        var body = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct));
        if (!res.IsSuccessStatusCode || First(body) is not JsonObject u) throw new ActionException("twitch.failed", $"Twitch did not say who logged in ({(int)res.StatusCode})");
        return (u["id"]!.GetValue<string>(), u["login"]!.GetValue<string>());
    }

    // ---------- tokens ----------

    private Tokens ReadTokens(JsonNode? body) => new(
        body!["access_token"]!.GetValue<string>(), body["refresh_token"]!.GetValue<string>(),
        _time.GetUtcNow().AddSeconds((body["expires_in"]?.GetValue<int>() ?? 3600) - 60));

    /// <summary>A working access token (refreshed when it ran out). Throws twitch.not-logged-in.</summary>
    private async Task<(string clientId, string userId, string access)> AuthAsync(CancellationToken ct, bool forceRefresh = false)
    {
        string? clientId, userId;
        Tokens? t;
        lock (_gate) { clientId = _stored.ClientId; userId = _stored.UserId; t = _tokens; }
        if (clientId == null || userId == null || t == null)
            throw new ActionException("twitch.not-logged-in", "Log in to Twitch first (PC editor → Settings → Twitch)");
        if (!forceRefresh && t.Expires > _time.GetUtcNow()) return (clientId, userId, t.Access);
        await _refresh.WaitAsync(ct);
        try
        {
            lock (_gate) t = _tokens;
            if (t == null) throw new ActionException("twitch.not-logged-in", "Log in to Twitch first (PC editor → Settings → Twitch)");
            if (!forceRefresh && t.Expires > _time.GetUtcNow()) return (clientId, userId, t.Access);
            var r = await SendFormAsync("/oauth2/token", new()
            {
                ["client_id"] = clientId, ["grant_type"] = "refresh_token", ["refresh_token"] = t.Refresh,
            }, ct);
            if (!r.ok)
            {
                if (r.status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
                {
                    _log.LogInformation("Twitch: the login is no longer valid; log in again");
                    Logout();
                    throw new ActionException("twitch.not-logged-in", "The Twitch login ran out: log in again (PC editor → Settings → Twitch)");
                }
                throw new ActionException("twitch.failed", $"Twitch did not answer ({(int)r.status})");
            }
            var fresh = ReadTokens(r.body);
            lock (_gate) { _tokens = fresh; _stored = _stored with { Tokens = Encrypt(fresh) }; }
            Save();
            return (clientId, userId, fresh.Access);
        }
        finally { _refresh.Release(); }
    }

    // ---------- the channel ----------

    /// <summary>Reads the channel info from Twitch now (quietly: a failure keeps the last known info).</summary>
    public async Task RefreshInfoAsync()
    {
        if (!LoggedIn) return;
        try
        {
            var info = await GetInfoAsync(_stop.Token);
            bool changed;
            lock (_gate) { changed = _info != info && (_info == null || !Same(_info, info)); _info = info; _error = null; }
            if (changed) Changed?.Invoke();
        }
        catch (Exception e) when (e is ActionException or HttpRequestException or JsonException or TaskCanceledException)
        {
            _log.LogDebug("Twitch channel info: {Msg}", e.Message);
        }
    }

    private static bool Same(ChannelInfo a, ChannelInfo b) =>
        a.GameId == b.GameId && a.GameName == b.GameName && a.Title == b.Title && a.Language == b.Language && a.Tags.SequenceEqual(b.Tags);

    public async Task<ChannelInfo> GetInfoAsync(CancellationToken ct)
    {
        var (status, body) = await HelixAsync(HttpMethod.Get, "/helix/channels?broadcaster_id={me}", null, ct);
        if (status != HttpStatusCode.OK || First(body) is not JsonObject c) throw new ActionException("twitch.failed", $"Twitch did not give the channel info ({(int)status})");
        return new ChannelInfo(Str(c["game_id"]), Str(c["game_name"]), Str(c["title"]), Str(c["broadcaster_language"]),
            (c["tags"] as JsonArray ?? []).Select(t => t?.GetValue<string>()).OfType<string>().ToList());
    }

    /// <summary>Helix's data[0], or null (an empty list is not an error to crash on).</summary>
    private static JsonNode? First(JsonNode? body) => body?["data"] is JsonArray { Count: > 0 } a ? a[0] : null;

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    /// <summary>
    /// Changes the stream info: only what is given. <paramref name="category"/> is a name ("League of Legends"), found
    /// on Twitch (exact name first, else the first search hit). Tags: up to 10, letters and numbers, no spaces, max 25.
    /// </summary>
    public async Task SetInfoAsync(string? title, string? category, string? language, IReadOnlyList<string>? tags, CancellationToken ct)
    {
        var body = new JsonObject();
        if (!string.IsNullOrWhiteSpace(title)) body["title"] = title.Trim().Length <= 140 ? title.Trim() : throw new ActionException("params.invalid", "The title can be 140 characters at most");
        if (!string.IsNullOrWhiteSpace(category)) body["game_id"] = await FindCategoryAsync(category.Trim(), ct);
        if (!string.IsNullOrWhiteSpace(language)) body["broadcaster_language"] = language.Trim().ToLowerInvariant();
        if (tags != null)
        {
            var clean = tags.Select(t => t.Trim().TrimStart('#')).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (clean.Count > 10 || clean.Any(t => t.Length > 25 || !t.All(char.IsLetterOrDigit)))
                throw new ActionException("params.invalid", "Up to 10 tags; each one letters and numbers only (no spaces), 25 at most");
            body["tags"] = new JsonArray(clean.Select(t => (JsonNode)JsonValue.Create(t)).ToArray());
        }
        if (body.Count == 0) return;
        var (status, answer) = await HelixAsync(HttpMethod.Patch, "/helix/channels?broadcaster_id={me}", body, ct);
        if (status != HttpStatusCode.NoContent && status != HttpStatusCode.OK)
            throw new ActionException("twitch.failed", $"Twitch refused the change ({(int)status}{(Str(answer?["message"]) is { } m ? ": " + m : "")})");
        _log.LogInformation("Twitch stream info changed: {Fields}", string.Join(", ", body.Select(p => p.Key)));
        await RefreshInfoAsync();
    }

    /// <summary>
    /// Category names for the key form's list: Twitch's search for <paramref name="query"/>, or (no query) the channel's
    /// own category first, then the most watched ones now. Empty when not logged in.
    /// </summary>
    public async Task<IReadOnlyList<string>> CategoriesAsync(string? query, CancellationToken ct)
    {
        if (!LoggedIn) return [];
        var q = query?.Trim() ?? "";
        var path = q.Length > 0 ? "/helix/search/categories?first=20&query=" + Uri.EscapeDataString(q) : "/helix/games/top?first=40";
        var (status, body) = await HelixAsync(HttpMethod.Get, path, null, ct);
        var names = new List<string>();
        if (q.Length == 0 && Info?.GameName is { } mine) names.Add(mine);
        if (status == HttpStatusCode.OK && body?["data"] is JsonArray list)
            names.AddRange(list.Select(g => Str(g?["name"])).OfType<string>());
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task<string> FindCategoryAsync(string name, CancellationToken ct)
    {
        var (status, body) = await HelixAsync(HttpMethod.Get, "/helix/games?name=" + Uri.EscapeDataString(name), null, ct);
        if (status == HttpStatusCode.OK && Str(First(body)?["id"]) is { } id) return id;
        (status, body) = await HelixAsync(HttpMethod.Get, "/helix/search/categories?first=5&query=" + Uri.EscapeDataString(name), null, ct);
        if (status == HttpStatusCode.OK && body?["data"] is JsonArray list && list.Count > 0)
        {
            var exact = list.FirstOrDefault(g => string.Equals(Str(g?["name"]), name, StringComparison.OrdinalIgnoreCase)) ?? list[0];
            if (Str(exact?["id"]) is { } found) return found;
        }
        throw new ActionException("twitch.category-not-found", $"Twitch has no category '{name}'");
    }

    /// <summary>One Helix call with the login ({me} = the logged-in channel); a 401 refreshes the token once.</summary>
    private async Task<(HttpStatusCode status, JsonNode? body)> HelixAsync(HttpMethod method, string path, JsonObject? body, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var (clientId, userId, access) = await AuthAsync(ct, forceRefresh: attempt > 0);
            using var req = new HttpRequestMessage(method, _apiBase + path.Replace("{me}", Uri.EscapeDataString(userId)));
            req.Headers.Add("Client-Id", clientId);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            if (body != null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            HttpResponseMessage res;
            try { res = await _http.SendAsync(req, ct); }
            catch (HttpRequestException e) { throw new ActionException("twitch.failed", $"Twitch can't be reached: {e.Message}"); }
            using (res)
            {
                if (res.StatusCode == HttpStatusCode.Unauthorized && attempt == 0) continue;
                var text = await res.Content.ReadAsStringAsync(ct);
                JsonNode? node = null;
                try { if (text.Length > 0) node = JsonNode.Parse(text); } catch (JsonException) { }
                return (res.StatusCode, node);
            }
        }
    }

    // ---------- HTTP helpers ----------

    private async Task<(bool ok, HttpStatusCode status, JsonNode? body)> SendFormAsync(string path, Dictionary<string, string> form, CancellationToken ct)
    {
        using var res = await _http.PostAsync(_authBase + path, new FormUrlEncodedContent(form), ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        JsonNode? node = null;
        try { if (text.Length > 0) node = JsonNode.Parse(text); } catch (JsonException) { }
        return (res.IsSuccessStatusCode, res.StatusCode, node);
    }

    private async Task<JsonNode> PostFormAsync(string path, Dictionary<string, string> form, CancellationToken ct)
    {
        try
        {
            var r = await SendFormAsync(path, form, ct);
            if (!r.ok || r.body == null)
                throw new ActionException("twitch.failed", $"Twitch refused ({(int)r.status}{(Str(r.body?["message"]) is { } m ? ": " + m : "")})");
            return r.body;
        }
        catch (HttpRequestException e) { throw new ActionException("twitch.failed", $"Twitch can't be reached: {e.Message}"); }
    }

    // ---------- the file (this PC only) ----------

    private Stored Load()
    {
        try { if (File.Exists(_file)) return JsonSerializer.Deserialize<Stored>(File.ReadAllBytes(_file), Json) ?? new(null, null, null, null); }
        catch (Exception e) when (e is JsonException or IOException) { _log.LogWarning("twitch.json unreadable: {Msg}", e.Message); }
        return new(null, null, null, null);
    }

    private void Save()
    {
        Stored copy;
        lock (_gate) copy = _stored;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            Backup.RestorePointStore.WriteAtomic(_file, JsonSerializer.SerializeToUtf8Bytes(copy, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log.LogWarning("Could not save twitch.json: {Msg}", e.Message); }
    }

    private static string Encrypt(Tokens t) => Convert.ToBase64String(Protect(JsonSerializer.SerializeToUtf8Bytes(t, Json)));

    private Tokens? Decrypt(string? text)
    {
        if (text == null) return null;
        try { return JsonSerializer.Deserialize<Tokens>(Unprotect(Convert.FromBase64String(text)), Json); }
        catch (Exception e) when (e is FormatException or JsonException or CryptographicFailure)
        {
            _log.LogInformation("Twitch login can't be read on this PC / for this user: log in again");
            return null;
        }
    }

    // DPAPI (this Windows user). Elsewhere (a future Linux agent) the bytes are kept as they are.
    private sealed class CryptographicFailure(string m) : Exception(m);

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);

    private static byte[] Protect(byte[] data) => OperatingSystem.IsWindows() ? Dpapi(data, protect: true) : data;
    private static byte[] Unprotect(byte[] data) => OperatingSystem.IsWindows() ? Dpapi(data, protect: false) : data;

    private static byte[] Dpapi(byte[] data, bool protect)
    {
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var input = new Blob { Size = data.Length, Data = handle.AddrOfPinnedObject() };
            var ok = protect
                ? CryptProtectData(ref input, "Kopche Twitch login", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1 /* UI_FORBIDDEN */, out var output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!ok) throw new CryptographicFailure($"DPAPI failed ({Marshal.GetLastWin32Error()})");
            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally { LocalFree(output.Data); }
        }
        finally { handle.Free(); }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _poll?.Dispose();
    }
}
