using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Kopche.Plugins.Obs;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Tests;

/// <summary>
/// Just enough of obs-websocket v5 (Hello/Identify/Identified with auth, requests, events) to test Kopche's
/// OBS client: scenes, stream/record outputs, input mute. Can be stopped and started again on the same port.
/// </summary>
public sealed class FakeObsServer : IAsyncDisposable
{
    public int Port { get; }
    public string Password { get; set; } = "secret";
    public List<string> Scenes { get; } = ["Main", "BRB", "Starting soon", "Ending"];
    public string Scene { get; private set; } = "Main";
    public bool Recording { get; private set; }
    public bool Streaming { get; private set; }
    public Dictionary<string, bool> Inputs { get; } = new() { ["Mic/Aux"] = false };
    /// <summary>Global audio (Settings → Audio): heard in every scene.</summary>
    public HashSet<string> Global { get; } = ["Mic/Aux"];
    /// <summary>Scene items per scene: id, source, visible.</summary>
    public Dictionary<string, List<(int Id, string Source, bool Enabled)>> Items { get; } = new();
    public ConcurrentQueue<string> Requests { get; } = new();
    /// <summary>Inputs that got a SetInputSettings (the camera refresh after Windows' camera switch).</summary>
    public ConcurrentQueue<string> SettingsSet { get; } = new();
    /// <summary>M23: an input's kind and settings (others are "fake" with no settings).</summary>
    public Dictionary<string, (string Kind, JsonObject Settings)> Kinds { get; } = new();
    public int Connections;

    private WebApplication? _app;
    private readonly ConcurrentDictionary<WebSocket, SemaphoreSlim> _clients = new();

    public FakeObsServer(int port) => Port = port;

    public async Task StartAsync()
    {
        var b = WebApplication.CreateSlimBuilder();
        b.Logging.ClearProviders();
        b.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, Port));
        _app = b.Build();
        _app.UseWebSockets();
        _app.Run(async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync("obswebsocket.json");
            await ServeAsync(ws, ctx.RequestAborted);
        });
        await _app.StartAsync();
    }

    /// <summary>OBS quits: sockets dropped, port closed.</summary>
    public async Task StopAsync()
    {
        foreach (var ws in _clients.Keys) ws.Abort();
        if (_app != null) { await _app.StopAsync(); await _app.DisposeAsync(); _app = null; }
    }

    private async Task ServeAsync(WebSocket ws, CancellationToken ct)
    {
        Interlocked.Increment(ref Connections);
        var salt = "c2FsdA==";
        var challenge = Guid.NewGuid().ToString("N");
        var send = new SemaphoreSlim(1, 1);
        await SendAsync(ws, send, new JsonObject
        {
            ["op"] = 0,
            ["d"] = new JsonObject { ["obsWebSocketVersion"] = "5.5.0-fake", ["rpcVersion"] = 1, ["authentication"] = new JsonObject { ["salt"] = salt, ["challenge"] = challenge } },
        });
        var identify = await ReceiveAsync(ws, ct);
        if (identify?["d"]?["authentication"]?.GetValue<string>() != ObsClient.AuthString(Password, salt, challenge))
        {
            await ws.CloseAsync((WebSocketCloseStatus)4009, "Authentication failed.", ct);
            return;
        }
        await SendAsync(ws, send, new JsonObject { ["op"] = 2, ["d"] = new JsonObject { ["negotiatedRpcVersion"] = 1 } });
        _clients[ws] = send;
        try
        {
            while (await ReceiveAsync(ws, ct) is { } msg)
            {
                if (msg["op"]?.GetValue<int>() != 6) continue;
                var d = (JsonObject)msg["d"]!;
                var type = d["requestType"]!.GetValue<string>();
                Requests.Enqueue(type);
                var (ok, code, data, then) = Handle(type, d["requestData"] as JsonObject);
                await SendAsync(ws, send, new JsonObject
                {
                    ["op"] = 7,
                    ["d"] = new JsonObject
                    {
                        ["requestType"] = type, ["requestId"] = d["requestId"]!.GetValue<string>(),
                        ["requestStatus"] = new JsonObject { ["result"] = ok, ["code"] = code, ["comment"] = ok ? null : $"fake: {type} failed" },
                        ["responseData"] = data,
                    },
                });
                if (then != null) await then();
            }
        }
        catch (Exception) { /* aborted */ }
        finally { _clients.TryRemove(ws, out _); }
    }

    private (bool ok, int code, JsonObject? data, Func<Task>? then) Handle(string type, JsonObject? req)
    {
        switch (type)
        {
            case "GetCurrentProgramScene": return (true, 100, new JsonObject { ["currentProgramSceneName"] = Scene, ["sceneName"] = Scene }, null);
            case "GetStreamStatus": return (true, 100, new JsonObject { ["outputActive"] = Streaming }, null);
            case "GetRecordStatus": return (true, 100, new JsonObject { ["outputActive"] = Recording, ["outputPaused"] = false }, null);
            case "GetReplayBufferStatus": return (false, 604, null, null); // not configured
            case "GetVirtualCamStatus": return (true, 100, new JsonObject { ["outputActive"] = false }, null);
            case "GetStudioModeEnabled": return (true, 100, new JsonObject { ["studioModeEnabled"] = false }, null);
            case "GetSceneList":
                var list = new JsonArray();
                for (var i = 0; i < Scenes.Count; i++) // obs-websocket numbers scenes from the bottom of the list
                    list.Add(new JsonObject { ["sceneName"] = Scenes[i], ["sceneUuid"] = UuidOf(Scenes[i]), ["sceneIndex"] = Scenes.Count - 1 - i });
                return (true, 100, new JsonObject { ["currentProgramSceneName"] = Scene, ["scenes"] = list }, null);
            case "SetCurrentProgramScene":
                var scene = req!["sceneName"]!.GetValue<string>();
                if (!Scenes.Contains(scene)) return (false, 600, null, null);
                return (true, 100, null, () => SwitchSceneAsync(scene));
            case "StartRecord": return Recording ? (false, 500, null, null) : (true, 100, null, () => SetRecordingAsync(true));
            case "StopRecord": return !Recording ? (false, 501, null, null) : (true, 100, new JsonObject { ["outputPath"] = "C:/fake.mkv" }, () => SetRecordingAsync(false));
            case "StartStream": return (true, 100, null, () => SetStreamingAsync(true));
            case "StopStream": return (true, 100, null, () => SetStreamingAsync(false));
            case "GetInputMute":
                var input = req!["inputName"]!.GetValue<string>();
                return Inputs.TryGetValue(input, out var m) ? (true, 100, new JsonObject { ["inputMuted"] = m }, null) : (false, 600, null, null);
            case "SetInputMute":
                var name = req!["inputName"]!.GetValue<string>();
                if (!Inputs.ContainsKey(name)) return (false, 600, null, null);
                var muted = req["inputMuted"]!.GetValue<bool>();
                return (true, 100, null, () => SetInputMuteAsync(name, muted));
            case "GetInputList":
                return (true, 100, new JsonObject { ["inputs"] = new JsonArray(Inputs.Keys.Concat(Items.Values.SelectMany(v => v.Select(i => i.Source))).Distinct()
                    .Where(n => !Scenes.Contains(n)).Select(n => (JsonNode)new JsonObject { ["inputName"] = n, ["inputUuid"] = InUuid(n), ["inputKind"] = Kinds.TryGetValue(n, out var k) ? k.Kind : "fake" }).ToArray()) }, null);
            case "GetInputSettings":
                var si = req!["inputName"]!.GetValue<string>();
                if (!Inputs.ContainsKey(si)) return (false, 600, null, null);
                return (true, 100, new JsonObject { ["inputSettings"] = Kinds.TryGetValue(si, out var ks) ? ks.Settings.DeepClone() : new JsonObject(), ["inputKind"] = Kinds.TryGetValue(si, out var kk) ? kk.Kind : "fake" }, null);
            case "CreateInput":
                var ci = req!["inputName"]!.GetValue<string>();
                var cs = req["sceneName"]!.GetValue<string>();
                if (Inputs.ContainsKey(ci) || Scenes.Contains(ci)) return (false, 601, null, null);
                if (!Scenes.Contains(cs)) return (false, 600, null, null);
                Inputs[ci] = false;
                Kinds[ci] = (req["inputKind"]!.GetValue<string>(), req["inputSettings"] as JsonObject is { } set ? (JsonObject)set.DeepClone() : new JsonObject());
                var cid = NewItem(cs, ci);
                return (true, 100, new JsonObject { ["inputUuid"] = InUuid(ci), ["sceneItemId"] = cid }, () => EmitAsync("InputCreated", new JsonObject { ["inputName"] = ci }));
            case "CreateSceneItem":
                var ns = req!["sceneName"]!.GetValue<string>();
                var nsrc = req["sourceName"]!.GetValue<string>();
                if (!Scenes.Contains(ns) || !Inputs.ContainsKey(nsrc)) return (false, 600, null, null);
                var nid = NewItem(ns, nsrc);
                return (true, 100, new JsonObject { ["sceneItemId"] = nid }, () => EmitAsync("SceneItemCreated", new JsonObject { ["sceneName"] = ns, ["sourceName"] = nsrc, ["sceneItemId"] = nid }));
            case "RemoveInput":
                // Like OBS 32 (with canvases): answers OK, but a source still in a scene stays.
                var ri = req!["inputName"]!.GetValue<string>();
                if (!Inputs.ContainsKey(ri)) return (false, 600, null, null);
                if (Items.Values.Any(l => l.Any(i => i.Source == ri))) return (true, 100, null, null);
                Inputs.Remove(ri);
                Kinds.Remove(ri);
                return (true, 100, null, () => EmitAsync("InputRemoved", new JsonObject { ["inputName"] = ri }));
            case "RemoveSceneItem":
                // Like real OBS: the last scene item of a source going removes the source itself.
                var rs = req!["sceneName"]!.GetValue<string>();
                var rid = req["sceneItemId"]!.GetValue<int>();
                if (!Items.TryGetValue(rs, out var rl) || rl.All(i => i.Id != rid)) return (false, 600, null, null);
                var rsrc = rl.First(i => i.Id == rid).Source;
                rl.RemoveAll(i => i.Id == rid);
                var last = !Items.Values.Any(l => l.Any(i => i.Source == rsrc)) && Kinds.ContainsKey(rsrc);
                if (last) { Inputs.Remove(rsrc); Kinds.Remove(rsrc); }
                return (true, 100, null, async () =>
                {
                    await EmitAsync("SceneItemRemoved", new JsonObject { ["sceneName"] = rs, ["sourceName"] = rsrc, ["sceneItemId"] = rid });
                    if (last) await EmitAsync("InputRemoved", new JsonObject { ["inputName"] = rsrc });
                });
            case "GetSpecialInputs":
                var sp = new JsonObject { ["desktop1"] = null, ["desktop2"] = null, ["mic1"] = null };
                var g = Global.ToList();
                if (g.Count > 0) sp["mic1"] = g[0];
                if (g.Count > 1) sp["desktop1"] = g[1];
                return (true, 100, sp, null);
            case "GetSceneItemList":
                var sn = req!["sceneName"]!.GetValue<string>();
                if (!Scenes.Contains(sn)) return (false, 600, null, null);
                return (true, 100, new JsonObject { ["sceneItems"] = new JsonArray(Items.GetValueOrDefault(sn, []).Select(i =>
                    (JsonNode)new JsonObject { ["sceneItemId"] = i.Id, ["sourceName"] = i.Source, ["sceneItemEnabled"] = i.Enabled }).ToArray()) }, null);
            case "SetSceneItemEnabled":
                var sc = req!["sceneName"]!.GetValue<string>();
                var id = req["sceneItemId"]!.GetValue<int>();
                var en = req["sceneItemEnabled"]!.GetValue<bool>();
                if (!Items.TryGetValue(sc, out var its) || its.All(i => i.Id != id)) return (false, 600, null, null);
                return (true, 100, null, () => SetItemAsync(sc, id, en));
            case "SetInputSettings":
                var setIn = req!["inputName"]!.GetValue<string>();
                if (!Inputs.ContainsKey(setIn) && !Kinds.ContainsKey(setIn)) return (false, 600, null, null);
                SettingsSet.Enqueue(setIn);
                return (true, 100, null, null);
            default: return (false, 204, null, null); // unknown request type
        }
    }

    // ---------- things that happen "in OBS" (the user clicks there) ----------

    public async Task SwitchSceneAsync(string scene)
    {
        Scene = scene;
        await EmitAsync("CurrentProgramSceneChanged", new JsonObject { ["sceneName"] = scene });
    }

    public async Task SetRecordingAsync(bool on)
    {
        await EmitAsync("RecordStateChanged", new JsonObject { ["outputActive"] = !on, ["outputState"] = on ? "OBS_WEBSOCKET_OUTPUT_STARTING" : "OBS_WEBSOCKET_OUTPUT_STOPPING" });
        await Task.Delay(50);
        Recording = on;
        await EmitAsync("RecordStateChanged", new JsonObject { ["outputActive"] = on, ["outputState"] = on ? "OBS_WEBSOCKET_OUTPUT_STARTED" : "OBS_WEBSOCKET_OUTPUT_STOPPED" });
    }

    /// <summary>Stable per scene, survives renames (like OBS's sceneUuid).</summary>
    public string UuidOf(string scene) => _uuids.TryGetValue(scene, out var u) ? u : _uuids[scene] = "u-" + scene.ToLowerInvariant().Replace(' ', '-');
    private readonly Dictionary<string, string> _uuids = new();

    public async Task AddSceneAsync(string scene)
    {
        Scenes.Insert(0, scene);
        await EmitAsync("SceneCreated", new JsonObject { ["sceneName"] = scene, ["sceneUuid"] = UuidOf(scene), ["isGroup"] = false });
    }

    public async Task RemoveSceneAsync(string scene)
    {
        Scenes.Remove(scene);
        await EmitAsync("SceneRemoved", new JsonObject { ["sceneName"] = scene, ["sceneUuid"] = UuidOf(scene), ["isGroup"] = false });
    }

    /// <summary>Drag in OBS's scene list: real OBS sends no event for this.</summary>
    public void MoveSceneSilently(string scene, int index)
    {
        Scenes.Remove(scene);
        Scenes.Insert(index, scene);
    }

    public async Task RenameSceneAsync(string from, string to)
    {
        var uuid = UuidOf(from);
        _uuids[to] = uuid;
        Scenes[Scenes.IndexOf(from)] = to;
        if (Scene == from) Scene = to;
        await EmitAsync("SceneNameChanged", new JsonObject { ["sceneUuid"] = uuid, ["oldSceneName"] = from, ["sceneName"] = to });
    }

    public async Task SetStreamingAsync(bool on)
    {
        Streaming = on;
        await EmitAsync("StreamStateChanged", new JsonObject { ["outputActive"] = on, ["outputState"] = on ? "OBS_WEBSOCKET_OUTPUT_STARTED" : "OBS_WEBSOCKET_OUTPUT_STOPPED" });
    }

    private int NewItem(string scene, string source)
    {
        if (!Items.TryGetValue(scene, out var list)) Items[scene] = list = [];
        var id = Items.Values.SelectMany(v => v).Select(i => i.Id).DefaultIfEmpty(0).Max() + 1;
        list.Add((id, source, true));
        return id;
    }

    public async Task SetInputMuteAsync(string input, bool muted)
    {
        Inputs[input] = muted;
        await EmitAsync("InputMuteStateChanged", new JsonObject { ["inputName"] = input, ["inputMuted"] = muted });
    }

    public string InUuid(string input) => _inUuids.TryGetValue(input, out var u) ? u : _inUuids[input] = "in-" + input;
    private readonly Dictionary<string, string> _inUuids = new();

    public void AddItem(string scene, string source, bool enabled = true)
    {
        var list = Items.TryGetValue(scene, out var l) ? l : Items[scene] = [];
        list.Add((Items.Values.Sum(v => v.Count) + 1, source, enabled));
    }

    public bool ItemOn(string scene, string source) => Items[scene].First(i => i.Source == source).Enabled;

    public async Task SetItemAsync(string scene, int id, bool enabled)
    {
        var list = Items[scene];
        var i = list.FindIndex(x => x.Id == id);
        list[i] = list[i] with { Enabled = enabled };
        await EmitAsync("SceneItemEnableStateChanged", new JsonObject { ["sceneName"] = scene, ["sceneItemId"] = id, ["sceneItemEnabled"] = enabled });
    }

    public async Task RenameInputAsync(string from, string to)
    {
        _inUuids[to] = InUuid(from);
        if (Inputs.Remove(from, out var m)) Inputs[to] = m;
        foreach (var list in Items.Values)
            for (var i = 0; i < list.Count; i++) if (list[i].Source == from) list[i] = list[i] with { Source = to };
        await EmitAsync("InputNameChanged", new JsonObject { ["oldInputName"] = from, ["inputName"] = to, ["inputUuid"] = InUuid(to) });
    }

    private async Task EmitAsync(string type, JsonObject data)
    {
        foreach (var (ws, send) in _clients)
            await SendAsync(ws, send, new JsonObject { ["op"] = 5, ["d"] = new JsonObject { ["eventType"] = type, ["eventIntent"] = 1, ["eventData"] = data } });
    }

    private static async Task SendAsync(WebSocket ws, SemaphoreSlim send, JsonObject msg)
    {
        await send.WaitAsync();
        try { await ws.SendAsync(Encoding.UTF8.GetBytes(msg.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None); }
        catch (Exception) { }
        finally { send.Release(); }
    }

    private static async Task<JsonObject?> ReceiveAsync(WebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        WebSocketReceiveResult r;
        do
        {
            r = await ws.ReceiveAsync(buffer, ct);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buffer, 0, r.Count);
        } while (!r.EndOfMessage);
        return JsonNode.Parse(ms.ToArray()) as JsonObject;
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
