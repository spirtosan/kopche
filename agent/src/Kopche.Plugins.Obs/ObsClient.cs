using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Config;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;

namespace Kopche.Plugins.Obs;

/// <summary>Connection status, as sent to decks in the snapshot's agent.obs.</summary>
public static class ObsStatus
{
    public const string Connected = "connected", NotRunning = "not-running", Disabled = "disabled", AuthFailed = "auth-failed";
}

/// <summary>
/// obs-websocket v5 client (OBS 28+): Hello → Identify (auth) → Identified, requests, events. Keeps a cache of
/// OBS state fed only by OBS itself (initial reads + events, never polling) and reconnects while OBS is closed.
/// </summary>
public sealed class ObsClient : IDisposable
{
    private const int RpcVersion = 1;
    // General, Config, Scenes, Inputs, Transitions, Filters, Outputs, SceneItems, MediaInputs, Vendors, Ui (no high-volume events).
    private const int EventSubscriptions = 0x7FF;

    private readonly AgentOptions _options;
    private readonly ILogger _log;
    private readonly CancellationTokenSource _stop = new();
    /// <summary>The current connection attempt loop (M20: cancelled and started again when the settings change).</summary>
    private CancellationTokenSource _conn;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly Lock _gate = new();
    private ClientWebSocket? _socket;
    private Task? _loop;
    private long _requestId;
    private string _status;
    private bool _authFailLogged;

    // ---------- cached OBS state (only valid while connected) ----------
    public string? Scene { get; private set; }
    public bool Streaming { get; private set; }
    public bool Recording { get; private set; }
    public bool RecordingPaused { get; private set; }
    public bool? ReplayActive { get; private set; }   // null = replay buffer not set up in OBS
    public bool VirtualCam { get; private set; }
    public bool StudioMode { get; private set; }
    /// <summary>How long OBS has been live / recording (pauses not counted); null when not. Times from OBS's own status at connect.</summary>
    public TimeSpan? StreamTime => Streaming && _streamSince is { } s ? DateTime.UtcNow - s : null;
    public TimeSpan? RecordTime => Recording ? _recordBanked + (_recordSince is { } s ? DateTime.UtcNow - s : TimeSpan.Zero) : null;
    private DateTime? _streamSince, _recordSince;
    private TimeSpan _recordBanked;
    /// <summary>Scenes in the order OBS shows them (top first). Null until the first list arrives.</summary>
    public IReadOnlyList<ObsScene>? Scenes { get; private set; }
    /// <summary>The scene list changed (added, removed, renamed, reordered).</summary>
    public event Action? ScenesChanged;
    /// <summary>OBS's sources (inputs), for the source slots. Null until the first list arrives.</summary>
    public IReadOnlyList<ObsInput>? Inputs { get; private set; }
    /// <summary>The source list changed (added, removed, renamed).</summary>
    public event Action? InputsChanged;
    /// <summary>OBS's global audio sources (Settings → Audio: Desktop Audio, Mic/Aux): heard in every scene.</summary>
    public IReadOnlySet<string> GlobalAudio { get; private set; } = new HashSet<string>();
    /// <summary>The items of the scene that is live now (top level), from OBS. Null while unknown.</summary>
    public IReadOnlyList<ObsItem>? ProgramItems { get; private set; }

    public ConcurrentDictionary<string, bool> InputMuted { get; } = new(StringComparer.Ordinal);
    public ConcurrentDictionary<string, bool> ItemVisible { get; } = new(StringComparer.Ordinal);   // "scene/item"
    public ConcurrentDictionary<string, bool> FilterEnabled { get; } = new(StringComparer.Ordinal); // "source/filter"
    private readonly ConcurrentDictionary<(string scene, int id), string> _itemNames = new();
    private readonly ConcurrentDictionary<string, byte> _loading = new(StringComparer.Ordinal);

    /// <summary>Any OBS state or the connection status changed.</summary>
    public event Action? Changed;

    public ObsClient(AgentOptions options, ILogger<ObsClient> log)
    {
        _options = options;
        _log = log;
        _status = options.ObsEnabled ? ObsStatus.NotRunning : ObsStatus.Disabled;
        _conn = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var ct = _conn.Token;
        if (options.ObsEnabled) _loop = Task.Run(() => RunAsync(ct));
        options.ObsSettingsChanged += Reconnect;
    }

    /// <summary>M20: on/off, host, port or password changed: drop the connection and connect again with the new ones.</summary>
    public void Reconnect()
    {
        if (_stop.IsCancellationRequested) return;
        CancellationTokenSource old;
        Task? oldLoop;
        lock (_gate) { old = _conn; oldLoop = _loop; _conn = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token); _loop = null; }
        old.Cancel();
        try { _socket?.Abort(); } catch { }
        try { oldLoop?.Wait(3000); } catch { }
        old.Dispose();
        Disconnected();
        _authFailLogged = false;
        SetStatus(_options.ObsEnabled ? ObsStatus.NotRunning : ObsStatus.Disabled);
        _log.LogInformation("OBS connection settings changed: {State} {Host}:{Port}", _options.ObsEnabled ? "on" : "off", _options.ObsHost, _options.ObsPort);
        if (_options.ObsEnabled)
        {
            var ct = _conn.Token;
            lock (_gate) _loop = Task.Run(() => RunAsync(ct));
        }
    }

    public string Status { get { lock (_gate) return _status; } }
    public bool IsConnected => Status == ObsStatus.Connected;

    // ---------- connection loop ----------

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await ConnectAndReadAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception e) when (e is WebSocketException or IOException or System.Net.Http.HttpRequestException or OperationCanceledException)
            {
                _log.LogDebug("OBS not reachable: {Msg}", e.Message);
            }
            catch (Exception e) { _log.LogWarning(e, "OBS connection failed"); }
            Disconnected();
            try { await Task.Delay(Status == ObsStatus.AuthFailed ? TimeSpan.FromSeconds(30) : _options.ObsRetry, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task ConnectAndReadAsync(CancellationToken ct)
    {
        using var socket = new ClientWebSocket();
        socket.Options.AddSubProtocol("obswebsocket.json");
        using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connectTimeout.CancelAfter(TimeSpan.FromSeconds(3));
            await socket.ConnectAsync(new Uri($"ws://{_options.ObsHost}:{_options.ObsPort}"), connectTimeout.Token);
        }

        // Hello (op 0) → Identify (op 1) → Identified (op 2)
        var hello = await ReceiveAsync(socket, ct) ?? throw new WebSocketException("closed before Hello");
        if (hello["op"]?.GetValue<int>() != 0) throw new WebSocketException("expected Hello");
        var identify = new JsonObject { ["rpcVersion"] = RpcVersion, ["eventSubscriptions"] = EventSubscriptions };
        if (hello["d"]?["authentication"] is JsonObject auth)
        {
            var password = PasswordOrNull();
            if (password == null) { SetStatus(ObsStatus.AuthFailed); LogAuthOnce("OBS asks for a password, but none is set (settings.json obs.password) and OBS's own config has none"); return; }
            identify["authentication"] = AuthString(password, auth["salt"]!.GetValue<string>(), auth["challenge"]!.GetValue<string>());
        }
        await SendRawAsync(socket, new JsonObject { ["op"] = 1, ["d"] = identify }, ct);
        var identified = await ReceiveAsync(socket, ct);
        if (identified == null)
        {
            if (socket.CloseStatus == (WebSocketCloseStatus)4009) { SetStatus(ObsStatus.AuthFailed); LogAuthOnce("OBS refused the password"); return; }
            throw new WebSocketException($"OBS closed the connection ({socket.CloseStatus} {socket.CloseStatusDescription})");
        }
        if (identified["op"]?.GetValue<int>() != 2) throw new WebSocketException("expected Identified");

        _authFailLogged = false;
        _socket = socket;
        _log.LogInformation("Connected to OBS {Version} at {Host}:{Port}", hello["d"]?["obsWebSocketVersion"], _options.ObsHost, _options.ObsPort);
        var reader = ReadLoopAsync(socket, ct);
        _ = SceneOrderCheckAsync(socket, ct);
        try
        {
            await LoadInitialStateAsync(ct);
            SetStatus(ObsStatus.Connected);
            await reader;
        }
        finally { _socket = null; }
    }

    private async Task ReadLoopAsync(ClientWebSocket socket, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var msg = await ReceiveAsync(socket, ct);
            if (msg == null) return; // OBS closed (quit)
            var d = msg["d"] as JsonObject;
            switch (msg["op"]?.GetValue<int>())
            {
                case 5: OnEvent(d?["eventType"]?.GetValue<string>(), d?["eventData"] as JsonObject); break;
                case 7:
                    var id = d?["requestId"]?.GetValue<string>();
                    if (id != null && _pending.TryRemove(id, out var tcs)) tcs.TrySetResult(d!);
                    break;
            }
        }
    }

    private void Disconnected()
    {
        foreach (var (_, tcs) in _pending) tcs.TrySetException(new ActionException("obs.not-running", "OBS closed the connection"));
        _pending.Clear();
        InputMuted.Clear(); ItemVisible.Clear(); FilterEnabled.Clear(); _itemNames.Clear();
        Scene = null;
        ProgramItems = null;
        if (Status == ObsStatus.Connected) _log.LogInformation("OBS disconnected");
        if (Status != ObsStatus.AuthFailed) SetStatus(ObsStatus.NotRunning);
        else Changed?.Invoke();
    }

    private void SetStatus(string status)
    {
        bool changed;
        lock (_gate) { changed = _status != status; _status = status; }
        if (changed) Changed?.Invoke();
    }

    private void LogAuthOnce(string msg)
    {
        if (_authFailLogged) return;
        _authFailLogged = true;
        _log.LogWarning("OBS: {Msg}. Keys stay grey until it is fixed.", msg);
    }

    /// <summary>settings.json obs.password, else (OBS on this PC) the password OBS itself stores for obs-websocket.</summary>
    private string? PasswordOrNull()
    {
        if (!string.IsNullOrEmpty(_options.ObsPassword)) return _options.ObsPassword;
        if (_options.ObsHost is not ("127.0.0.1" or "localhost")) return null;
        try
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio", "plugin_config", "obs-websocket", "config.json");
            return File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file))?["server_password"]?.GetValue<string>() : null;
        }
        catch { return null; }
    }

    internal static string AuthString(string password, string salt, string challenge)
    {
        var secret = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password + salt)));
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(secret + challenge)));
    }

    // ---------- state ----------

    private async Task LoadInitialStateAsync(CancellationToken ct)
    {
        Scene = (await RequestAsync("GetCurrentProgramScene", null, ct))?["currentProgramSceneName"]?.GetValue<string>();
        var stream = await RequestAsync("GetStreamStatus", null, ct);
        Streaming = stream?["outputActive"]?.GetValue<bool>() ?? false;
        _streamSince = Streaming ? DateTime.UtcNow - Ms(stream?["outputDuration"]) : null;
        var rec = await RequestAsync("GetRecordStatus", null, ct);
        Recording = rec?["outputActive"]?.GetValue<bool>() ?? false;
        RecordingPaused = rec?["outputPaused"]?.GetValue<bool>() ?? false;
        _recordBanked = Recording ? Ms(rec?["outputDuration"]) : TimeSpan.Zero;
        _recordSince = Recording && !RecordingPaused ? DateTime.UtcNow : null;
        try { ReplayActive = (await RequestAsync("GetReplayBufferStatus", null, ct))?["outputActive"]?.GetValue<bool>(); }
        catch (ActionException) { ReplayActive = null; } // replay buffer not configured
        try { VirtualCam = (await RequestAsync("GetVirtualCamStatus", null, ct))?["outputActive"]?.GetValue<bool>() ?? false; }
        catch (ActionException) { VirtualCam = false; }
        StudioMode = (await RequestAsync("GetStudioModeEnabled", null, ct))?["studioModeEnabled"]?.GetValue<bool>() ?? false;
        await RefreshScenesAsync(ct);
        await RefreshInputsAsync(ct);
        await RefreshProgramItemsAsync(ct);
    }

    private async Task RefreshInputsAsync(CancellationToken ct)
    {
        try
        {
            var list = (await RequestAsync("GetInputList", null, ct))?["inputs"] as JsonArray ?? [];
            var inputs = list.OfType<JsonObject>()
                .Select(i => new ObsInput(i["inputName"]!.GetValue<string>(), i["inputUuid"]?.GetValue<string>() ?? i["inputName"]!.GetValue<string>(),
                    i["unversionedInputKind"]?.GetValue<string>() ?? i["inputKind"]?.GetValue<string>() ?? ""))
                .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            // M23: which program each "Application Audio Capture" listens to (its .exe).
            for (var n = 0; n < inputs.Count; n++)
            {
                if (!inputs[n].Kind.StartsWith(AppCapture.Kind, StringComparison.Ordinal)) continue;
                try
                {
                    var settings = (await RequestAsync("GetInputSettings", new JsonObject { ["inputName"] = inputs[n].Name }, ct))?["inputSettings"] as JsonObject;
                    inputs[n] = inputs[n] with { Exe = AppCapture.ExeOf(settings?["window"]?.GetValue<string>()) };
                }
                catch (ActionException) { }
            }
            var special = (await RequestAsync("GetSpecialInputs", null, ct)) ?? [];
            GlobalAudio = special.Select(p => p.Value?.GetValue<string?>()).OfType<string>().Where(n => n.Length > 0).ToHashSet(StringComparer.Ordinal);
            var old = Inputs;
            Inputs = inputs;
            if (old == null || !old.SequenceEqual(inputs)) InputsChanged?.Invoke();
        }
        catch (Exception e) when (e is ActionException or OperationCanceledException) { _log.LogDebug("OBS source list: {Msg}", e.Message); }
    }

    /// <summary>The live scene's items (what is on the stream), read again when the scene or its items change.</summary>
    private async Task RefreshProgramItemsAsync(CancellationToken ct)
    {
        try
        {
            var scene = Scene;
            if (scene == null) { ProgramItems = null; return; }
            var items = await SceneItemsAsync(scene, ct);
            if (Scene == scene) ProgramItems = items;
        }
        catch (Exception e) when (e is ActionException or OperationCanceledException) { _log.LogDebug("OBS scene items: {Msg}", e.Message); }
    }

    /// <summary>The top-level items of a scene (OBS's own list).</summary>
    public async Task<IReadOnlyList<ObsItem>> SceneItemsAsync(string scene, CancellationToken ct)
    {
        var list = (await RequestAsync("GetSceneItemList", new JsonObject { ["sceneName"] = scene }, ct))?["sceneItems"] as JsonArray ?? [];
        return list.OfType<JsonObject>()
            .Select(i => new ObsItem(i["sceneItemId"]!.GetValue<int>(), i["sourceName"]?.GetValue<string>() ?? "", i["sceneItemEnabled"]?.GetValue<bool>() ?? false))
            .ToList();
    }

    /// <summary>Events that change the source list or the live scene's items: read them again from OBS, then tell.</summary>
    private void OnListEvent(string? type, JsonObject? d)
    {
        var inputs = type is "InputCreated" or "InputRemoved" or "InputNameChanged" or "InputSettingsChanged";
        var items = type is "CurrentProgramSceneChanged" or "SceneItemCreated" or "SceneItemRemoved" or "SceneItemListReindexed"
            or "InputNameChanged" or "SceneNameChanged" or "SceneItemEnableStateChanged";
        if (!inputs && !items) return;
        _ = Task.Run(async () =>
        {
            if (inputs) await RefreshInputsAsync(_stop.Token);
            if (items) await RefreshProgramItemsAsync(_stop.Token);
            Changed?.Invoke();
            // Real OBS may still list a source for a moment after InputRemoved: read the list once more.
            if (type == "InputRemoved")
            {
                try { await Task.Delay(700, _stop.Token); } catch (OperationCanceledException) { return; }
                await RefreshInputsAsync(_stop.Token);
                Changed?.Invoke();
            }
        });
    }

    /// <summary>
    /// obs-websocket fires no event when scenes are reordered by drag (SceneListChanged is not sent for it), so the
    /// scene list alone is re-read every few seconds while connected. Everything else stays event-driven.
    /// </summary>
    private async Task SceneOrderCheckAsync(ClientWebSocket socket, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                await Task.Delay(_options.ObsSceneCheck, ct);
                if (ReferenceEquals(_socket, socket)) await RefreshScenesAsync(ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { _log.LogDebug("OBS scene check stopped: {Msg}", e.Message); }
    }

    private async Task RefreshScenesAsync(CancellationToken ct)
    {
        try
        {
            var list = (await RequestAsync("GetSceneList", null, ct))?["scenes"] as JsonArray ?? [];
            // obs-websocket numbers scenes from the bottom of OBS's list: highest index = top.
            var scenes = list.OfType<JsonObject>()
                .OrderByDescending(s => s["sceneIndex"]?.GetValue<int>() ?? 0)
                .Select(s => new ObsScene(s["sceneName"]!.GetValue<string>(), s["sceneUuid"]?.GetValue<string>() ?? s["sceneName"]!.GetValue<string>()))
                .ToList();
            var old = Scenes;
            Scenes = scenes;
            if (old == null || !old.SequenceEqual(scenes)) ScenesChanged?.Invoke();
        }
        catch (Exception e) when (e is ActionException or OperationCanceledException) { _log.LogDebug("OBS scene list: {Msg}", e.Message); }
    }

    private static TimeSpan Ms(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var ms) ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;

    /// <summary>Every OBS event by its type (raised before the caches above are updated; read OBS again if you need them).</summary>
    public event Action<string>? EventSeen;

    private void OnEvent(string? type, JsonObject? d)
    {
        if (type != null) EventSeen?.Invoke(type);
        switch (type)
        {
            case "CurrentProgramSceneChanged": Scene = d?["sceneName"]?.GetValue<string>(); break;
            case "StreamStateChanged":
                Streaming = d?["outputActive"]?.GetValue<bool>() ?? false;
                _streamSince = Streaming ? _streamSince ?? DateTime.UtcNow : null;
                break;
            case "RecordStateChanged":
                Recording = d?["outputActive"]?.GetValue<bool>() ?? false;
                var state = d?["outputState"]?.GetValue<string>();
                if (state == "OBS_WEBSOCKET_OUTPUT_PAUSED") RecordingPaused = true;
                else if (state is "OBS_WEBSOCKET_OUTPUT_RESUMED" or "OBS_WEBSOCKET_OUTPUT_STOPPED" or "OBS_WEBSOCKET_OUTPUT_STARTED") RecordingPaused = false;
                if (!Recording) (_recordBanked, _recordSince) = (TimeSpan.Zero, null);
                else if (RecordingPaused && _recordSince is { } since) (_recordBanked, _recordSince) = (_recordBanked + (DateTime.UtcNow - since), null);
                else if (!RecordingPaused) _recordSince ??= DateTime.UtcNow;
                break;
            case "ReplayBufferStateChanged": ReplayActive = d?["outputActive"]?.GetValue<bool>() ?? false; break;
            case "VirtualcamStateChanged": VirtualCam = d?["outputActive"]?.GetValue<bool>() ?? false; break;
            case "StudioModeStateChanged": StudioMode = d?["studioModeEnabled"]?.GetValue<bool>() ?? false; break;
            case "InputMuteStateChanged":
                if (d?["inputName"]?.GetValue<string>() is { } input) InputMuted[input] = d["inputMuted"]?.GetValue<bool>() ?? false;
                break;
            case "SceneItemEnableStateChanged":
                if (d?["sceneName"]?.GetValue<string>() is { } scene && d["sceneItemId"]?.GetValue<int>() is { } itemId &&
                    _itemNames.TryGetValue((scene, itemId), out var item))
                    ItemVisible[$"{scene}/{item}"] = d["sceneItemEnabled"]?.GetValue<bool>() ?? false;
                break;
            case "SourceFilterEnableStateChanged":
                if (d?["sourceName"]?.GetValue<string>() is { } src && d["filterName"]?.GetValue<string>() is { } filter)
                    FilterEnabled[$"{src}/{filter}"] = d["filterEnabled"]?.GetValue<bool>() ?? false;
                break;
            case "InputNameChanged" or "SceneNameChanged" or "SceneItemRemoved" or "SceneItemCreated" or "SourceFilterRemoved" or "SourceFilterNameChanged":
                // Names moved: forget the parametrised caches, they reload on the next read.
                InputMuted.Clear(); ItemVisible.Clear(); FilterEnabled.Clear(); _itemNames.Clear();
                if (type == "SceneNameChanged" && d?["oldSceneName"]?.GetValue<string>() == Scene) Scene = d?["sceneName"]?.GetValue<string>();
                if (type == "SceneNameChanged") _ = Task.Run(() => RefreshScenesAsync(_stop.Token));
                break;
            case "SceneCreated" or "SceneRemoved" or "SceneListChanged":
                _ = Task.Run(() => RefreshScenesAsync(_stop.Token));
                break;
            case "CurrentSceneCollectionChanged":
                // Another scene collection: scenes, sources and items are all different now. Read everything again.
                InputMuted.Clear(); ItemVisible.Clear(); FilterEnabled.Clear(); _itemNames.Clear();
                _ = Task.Run(async () =>
                {
                    try { Scene = (await RequestAsync("GetCurrentProgramScene", null, _stop.Token))?["currentProgramSceneName"]?.GetValue<string>(); }
                    catch (Exception e) when (e is ActionException or OperationCanceledException) { }
                    await RefreshScenesAsync(_stop.Token);
                    await RefreshInputsAsync(_stop.Token);
                    await RefreshProgramItemsAsync(_stop.Token);
                    Changed?.Invoke();
                });
                break;
            case "ExitStarted": _log.LogInformation("OBS is closing"); break;
            default: OnListEvent(type, d); return;
        }
        OnListEvent(type, d); // after the cache above is up to date (the live scene name)
        Changed?.Invoke();
    }

    /// <summary>
    /// Parametrised values (a source's mute, an item's visibility, a filter) are fetched the first time a key asks,
    /// then kept fresh by events. Until the answer arrives the value is unknown (null).
    /// </summary>
    public bool? Lookup(ConcurrentDictionary<string, bool> cache, string key, Func<CancellationToken, Task<bool>> load)
    {
        if (!IsConnected) return null;
        if (cache.TryGetValue(key, out var v)) return v;
        if (_loading.TryAdd(key, 0))
        {
            _ = Task.Run(async () =>
            {
                try { cache[key] = await load(_stop.Token); Changed?.Invoke(); }
                catch (Exception e) { _log.LogDebug("OBS lookup {Key} failed: {Msg}", key, e.Message); }
                finally { _loading.TryRemove(key, out _); }
            });
        }
        return null;
    }

    public async Task<int> SceneItemIdAsync(string scene, string item, CancellationToken ct)
    {
        var id = (await RequestAsync("GetSceneItemId", new JsonObject { ["sceneName"] = scene, ["sourceName"] = item }, ct))!["sceneItemId"]!.GetValue<int>();
        _itemNames[(scene, id)] = item;
        return id;
    }

    // ---------- requests ----------

    /// <summary>Sends a request and returns its responseData. Throws <see cref="ActionException"/> with obs.* codes.</summary>
    public async Task<JsonObject?> RequestAsync(string type, JsonObject? data, CancellationToken ct)
    {
        var socket = _socket;
        if (socket == null || socket.State != WebSocketState.Open)
            throw new ActionException("obs.not-running", Status == ObsStatus.AuthFailed ? "OBS refused the password" : "OBS is not running (or its WebSocket server is off)");
        var id = "k" + Interlocked.Increment(ref _requestId);
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        var d = new JsonObject { ["requestType"] = type, ["requestId"] = id };
        if (data != null) d["requestData"] = data;
        try
        {
            await SendRawAsync(socket, new JsonObject { ["op"] = 6, ["d"] = d }, ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            var resp = await tcs.Task.WaitAsync(timeout.Token);
            var status = resp["requestStatus"];
            if (status?["result"]?.GetValue<bool>() == true) return resp["responseData"] as JsonObject;
            var code = status?["code"]?.GetValue<int>() ?? 0;
            var comment = status?["comment"]?.GetValue<string>() ?? $"OBS error {code}";
            throw new ActionException(code switch
            {
                600 => type.Contains("Scene") && !type.Contains("Item") ? "obs.scene-not-found" : "obs.not-found",
                500 or 501 => "obs.wrong-state", // e.g. StopStream while not streaming
                604 => "obs.not-configured",
                _ => "obs.request-failed",
            }, comment);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ActionException("obs.request-failed", $"OBS did not answer {type}"); }
        finally { _pending.TryRemove(id, out _); }
    }

    /// <summary>Waits (bounded) until OBS confirms a change by event, so the deck gets the new look before "done".</summary>
    public async Task WaitForAsync(Func<bool> condition, TimeSpan max, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check() { if (condition()) tcs.TrySetResult(); }
        Changed += Check; // listen first, then look: an event between the two can't be missed
        Check();
        try { await tcs.Task.WaitAsync(max, ct); }
        catch (TimeoutException) { /* the event may come later; the look follows it anyway */ }
        finally { Changed -= Check; }
    }

    private async Task SendRawAsync(ClientWebSocket socket, JsonObject msg, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(msg.ToJsonString());
        await _sendLock.WaitAsync(ct);
        try { await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct); }
        finally { _sendLock.Release(); }
    }

    private static async Task<JsonObject?> ReceiveAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var ms = new MemoryStream();
        WebSocketReceiveResult r;
        do
        {
            r = await socket.ReceiveAsync(buffer, ct);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buffer, 0, r.Count);
        } while (!r.EndOfMessage);
        return JsonNode.Parse(ms.ToArray()) as JsonObject;
    }

    public void Dispose()
    {
        _options.ObsSettingsChanged -= Reconnect;
        _stop.Cancel();
        try { _socket?.Abort(); } catch { }
        try { _loop?.Wait(1000); } catch { }
        _stop.Dispose();
    }
}

public sealed record ObsScene(string Name, string Uuid);

/// <summary>An OBS source with settings of its own (mic, desktop audio, a game capture, a camera, an image…).</summary>
public sealed record ObsInput(string Name, string Uuid, string Kind, string? Exe = null);

/// <summary>One item of a scene: which source it shows and whether it is visible (the eye in OBS).</summary>
public sealed record ObsItem(int Id, string Source, bool Enabled);
