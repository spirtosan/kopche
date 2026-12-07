using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Config;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;

namespace Kopche.Plugins.Obs;

/// <summary>
/// "Camera on stream" (M30): the camera source slot's items in every OBS scene. Shown = at least one of them is
/// visible. The press shows or hides all of them at once, so a game scene you switch to later is right too. Read from
/// OBS (all scenes, kept fresh by OBS's item events).
/// <para>
/// Also: after Windows' camera switch is turned back on (<see cref="ICameraPrivacy"/>), OBS's camera sources stay
/// frozen until they reopen the camera. Kopche then refreshes every video capture device source in OBS (an empty
/// settings change: no flicker on stream).
/// </para>
/// </summary>
public sealed class ObsCamera : IDisposable
{
    public const string Kind = "dshow_input";
    private readonly ObsClient _obs;
    private readonly ObsSources _sources;
    private readonly ILogger _log;
    private readonly ICameraPrivacy? _windows;
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _busy = new(1, 1);
    private readonly Timer _debounce;
    private Dictionary<string, List<ObsItem>>? _items; // scene → the camera's items in it; null = not read yet
    private string? _itemsFor;                         // the source name _items was read for
    private bool? _windowsWas;

    public event Action? Changed;

    public ObsCamera(ObsClient obs, ObsSources sources, ILogger<ObsCamera> log, ICameraPrivacy? windows = null)
    {
        _obs = obs;
        _sources = sources;
        _log = log;
        _windows = windows;
        _debounce = new Timer(_ => _ = RefreshAsync(), null, Timeout.Infinite, Timeout.Infinite);
        obs.EventSeen += type =>
        {
            if (type is "SceneItemEnableStateChanged" or "SceneItemCreated" or "SceneItemRemoved" or "SceneCreated" or "SceneRemoved"
                or "SceneNameChanged" or "InputNameChanged" or "CurrentSceneCollectionChanged" or "SceneListChanged")
                Soon();
        };
        obs.ScenesChanged += Soon;
        obs.InputsChanged += Soon;
        sources.Changed += Soon;
        obs.Changed += () => { if (!obs.IsConnected) { lock (_gate) _items = null; } else if (Known == null) Soon(); };
        if (windows != null)
        {
            _windowsWas = windows.Allowed;
            windows.Changed += OnWindowsCamera;
        }
        Soon();
    }

    private void Soon() => _debounce.Change(150, Timeout.Infinite);

    private Dictionary<string, List<ObsItem>>? Known { get { lock (_gate) return _items; } }

    /// <summary>The slot's source is shown in some scene (null = not known: OBS closed, slot not chosen, still reading).</summary>
    public bool? Shown
    {
        get
        {
            if (!_obs.IsConnected || _sources.Resolve("camera") is not { } cam || !_sources.Found("camera")) return null;
            lock (_gate)
            {
                if (_items == null || _itemsFor != cam) return null;
                return _items.Values.Any(list => list.Any(i => i.Enabled));
            }
        }
    }

    /// <summary>"!" while OBS is on and the camera slot is not chosen or gone, or no scene has it (the key's badge).</summary>
    public string? Warning
    {
        get
        {
            if (!_obs.IsConnected) return null;
            if (_sources.Resolve("camera") == null || !_sources.Found("camera")) return "!";
            lock (_gate) return _items != null && _items.Count == 0 ? "!" : null;
        }
    }

    private async Task RefreshAsync()
    {
        if (!_obs.IsConnected) return;
        var cam = _sources.Resolve("camera");
        var fresh = new Dictionary<string, List<ObsItem>>(StringComparer.Ordinal);
        try
        {
            if (cam != null)
                foreach (var scene in (_obs.Scenes ?? []).Select(s => s.Name).Distinct())
                {
                    var mine = (await _obs.SceneItemsAsync(scene, CancellationToken.None)).Where(i => i.Source == cam).ToList();
                    if (mine.Count > 0) fresh[scene] = mine;
                }
        }
        catch (ActionException e) { _log.LogDebug("Camera items: {Msg}", e.Message); return; }
        lock (_gate) (_items, _itemsFor) = (fresh, cam);
        Changed?.Invoke();
    }

    /// <summary>Shows (true) / hides (false) the camera in every scene that has it; null = the other way round.</summary>
    public async Task SetAsync(bool? show, string? locale, CancellationToken ct)
    {
        if (!_obs.IsConnected) throw new ActionException("obs.not-running", "OBS is not running (or its WebSocket server is off)");
        if (_sources.Resolve("camera") is not { } cam || !_sources.Found("camera"))
        {
            var name = Lang.Pick(locale, ObsSources.Find("camera")!.Name);
            throw new ActionException("obs.source-not-set", $"choose the OBS source for '{name}' (Edit keys → OBS sources)");
        }
        await _busy.WaitAsync(ct);
        try
        {
            var all = new List<(string scene, ObsItem item)>();
            foreach (var scene in (_obs.Scenes ?? []).Select(s => s.Name).Distinct())
                foreach (var item in await _obs.SceneItemsAsync(scene, ct))
                    if (item.Source == cam) all.Add((scene, item));
            if (all.Count == 0) throw new ActionException("obs.camera-not-in-scene", $"no OBS scene shows '{cam}'");
            var want = show ?? !all.Any(a => a.item.Enabled);
            foreach (var (scene, item) in all.Where(a => a.item.Enabled != want))
                await _obs.RequestAsync("SetSceneItemEnabled", new JsonObject { ["sceneName"] = scene, ["sceneItemId"] = item.Id, ["sceneItemEnabled"] = want }, ct);
            lock (_gate)
            {
                _items = all.GroupBy(a => a.scene).ToDictionary(g => g.Key, g => g.Select(a => a.item with { Enabled = want }).ToList(), StringComparer.Ordinal);
                _itemsFor = cam;
            }
        }
        finally { _busy.Release(); }
        Changed?.Invoke();
    }

    private void OnWindowsCamera()
    {
        var now = _windows!.Allowed;
        var was = _windowsWas;
        _windowsWas = now;
        if (now == true && was == false) _ = ReviveAsync();
    }

    /// <summary>Windows' camera switch is back on: every OBS camera source reopens the camera (else its picture stays frozen).</summary>
    public async Task ReviveAsync()
    {
        if (!_obs.IsConnected) return;
        await Task.Delay(500); // Windows needs a moment before the camera can be opened again
        foreach (var input in (_obs.Inputs ?? []).Where(i => i.Kind == Kind))
        {
            try
            {
                await _obs.RequestAsync("SetInputSettings", new JsonObject { ["inputName"] = input.Name, ["inputSettings"] = new JsonObject(), ["overlay"] = true }, CancellationToken.None);
                _log.LogInformation("Camera for all apps is on again: OBS source \"{Source}\" reopened the camera", input.Name);
            }
            catch (ActionException e) { _log.LogInformation("OBS source {Source} not refreshed: {Msg}", input.Name, e.Message); }
        }
    }

    public void Dispose() => _debounce.Dispose();
}

/// <summary>obs.camera — "Camera on stream": show / hide the camera slot's source in every scene. <c>action</c> toggle / show / hide.</summary>
public sealed class ObsCameraPlugin(ObsClient obs, ObsCamera camera) : ObsAction(obs, "obs.camera")
{
    public override async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        bool? show = (Param.OptString(step, "action") ?? "toggle") switch
        {
            "toggle" => null,
            "show" => true,
            "hide" => false,
            var other => throw Param.Invalid("action", $"'{other}' must be toggle, show or hide"),
        };
        await camera.SetAsync(show, ctx.Locale, ct);
        return StepResult.Success;
    }
}
