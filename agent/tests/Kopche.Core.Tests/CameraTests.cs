using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Config;
using Kopche.Core.Platform;
using Kopche.Core.State;
using Kopche.Plugins.Builtin;
using Kopche.Plugins.Obs;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Kopche.Core.Tests;

/// <summary>M30 camera keys: "Camera on stream" (OBS, every scene) and "Camera for all apps" (Windows' switch) — fakes only.</summary>
public sealed class CameraTests : IAsyncLifetime
{
    private FakeObsServer _fake = null!;
    private string _dir = null!;
    private ObsClient _obs = null!;
    private ObsSources _sources = null!;
    private ObsCamera _camera = null!;
    private ObsStateProvider _state = null!;
    private readonly FakeWindowsCamera _windows = new();

    /// <summary>Windows' camera switch, by hand.</summary>
    private sealed class FakeWindowsCamera : ICameraPrivacy
    {
        public bool? Allowed { get; set; } = true;
        public bool BlockedForPc { get; set; }
        public event Action? Changed;
        public int Sets;
        public Task SetAsync(bool allow, CancellationToken ct)
        {
            if (allow && BlockedForPc) throw new ActionException("system.camera-pc-off", "off for the PC");
            Sets++;
            Flip(allow);
            return Task.CompletedTask;
        }
        public void Flip(bool allow) { Allowed = allow; Changed?.Invoke(); }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    public async Task InitializeAsync()
    {
        _fake = new FakeObsServer(FreePort());
        _fake.Scenes.Add("Game");
        _fake.Kinds["Webcam"] = ("dshow_input", new JsonObject());
        _fake.Kinds["Old cam"] = ("dshow_input", new JsonObject());
        _fake.AddItem("Main", "Webcam", enabled: false);
        _fake.AddItem("Game", "Webcam", enabled: false);
        _fake.AddItem("Game", "Old cam", enabled: false);
        _fake.AddItem("BRB", "BRB picture");
        await _fake.StartAsync();
        _dir = Path.Combine(Path.GetTempPath(), "kopche-camera-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
        var options = new AgentOptions { ConfigDir = _dir, ObsPort = _fake.Port, ObsPassword = "secret", ObsRetry = TimeSpan.FromMilliseconds(200), ObsSceneCheck = TimeSpan.FromMilliseconds(200) };
        _obs = new ObsClient(options, NullLogger<ObsClient>.Instance);
        var slots = new ObsSlots(_obs, options, NullLogger<ObsSlots>.Instance);
        _sources = new ObsSources(_obs, options, NullLogger<ObsSources>.Instance);
        _camera = new ObsCamera(_obs, _sources, NullLogger<ObsCamera>.Instance, _windows);
        _state = new ObsStateProvider(_obs, slots, null, _sources, _camera);
        await Until(() => _obs.IsConnected && _obs.Inputs is { Count: > 0 } && _obs.Scenes != null, "connected");
    }

    public async Task DisposeAsync()
    {
        _camera.Dispose();
        _state.Dispose();
        _obs.Dispose();
        await _fake.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static async Task Until(Func<bool> cond, string what, int ms = 5000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (!cond()) { if (DateTime.UtcNow > end) throw new TimeoutException(what); await Task.Delay(30); }
    }

    private object? Read(string name) => _state.Read(new StateRef(name, null));

    [Fact]
    public async Task Camera_key_is_grey_with_a_badge_until_the_camera_source_is_chosen()
    {
        Assert.Equal(Unavailable.Value, Read("obs.camera.shown"));
        Assert.Equal("!", Read("obs.camera.warning"));
        var e = await Assert.ThrowsAsync<ActionException>(() => _camera.SetAsync(null, "en", default));
        Assert.Equal("obs.source-not-set", e.Code);

        _sources.Set("camera", "Webcam");
        await Until(() => Read("obs.camera.shown") is false, "known: hidden everywhere");
        Assert.Null(Read("obs.camera.warning"));
    }

    [Fact]
    public async Task Camera_key_shows_and_hides_the_camera_in_every_scene_that_has_it()
    {
        _sources.Set("camera", "Webcam");
        await Until(() => Read("obs.camera.shown") is false, "hidden");

        await _camera.SetAsync(null, "en", default); // toggle: hidden everywhere → shown everywhere
        await Until(() => _fake.ItemOn("Main", "Webcam") && _fake.ItemOn("Game", "Webcam"), "shown in both scenes");
        Assert.False(_fake.ItemOn("Game", "Old cam")); // another source is not touched
        Assert.Equal(true, Read("obs.camera.shown"));

        await _camera.SetAsync(null, "en", default); // shown somewhere → hidden everywhere
        await Until(() => !_fake.ItemOn("Main", "Webcam") && !_fake.ItemOn("Game", "Webcam"), "hidden in both scenes");
        Assert.Equal(false, Read("obs.camera.shown"));
    }

    [Fact]
    public async Task Camera_shown_by_hand_in_one_scene_counts_as_shown_and_the_next_tap_hides_all()
    {
        _sources.Set("camera", "Webcam");
        await Until(() => Read("obs.camera.shown") is false, "hidden");
        var id = _fake.Items["Game"].First(i => i.Source == "Webcam").Id;
        await _fake.SetItemAsync("Game", id, true); // the person clicks the eye in OBS
        await Until(() => Read("obs.camera.shown") is true, "seen as shown");

        await _camera.SetAsync(null, "en", default);
        Assert.False(_fake.ItemOn("Game", "Webcam"));
        Assert.False(_fake.ItemOn("Main", "Webcam"));
    }

    [Fact]
    public async Task Show_and_hide_are_fixed_and_a_camera_in_no_scene_is_an_error()
    {
        _sources.Set("camera", "Webcam");
        await _camera.SetAsync(true, "en", default);
        await _camera.SetAsync(true, "en", default); // stays shown
        Assert.True(_fake.ItemOn("Main", "Webcam"));
        await _camera.SetAsync(false, "en", default);
        Assert.False(_fake.ItemOn("Main", "Webcam"));

        _fake.Inputs["Lonely cam"] = false;
        await _fake.RenameInputAsync("Lonely cam", "Lonely cam 2"); // makes Kopche read the source list again
        await Until(() => _obs.Inputs!.Any(i => i.Name == "Lonely cam 2"), "new source seen");
        _sources.Set("camera", "Lonely cam 2");
        var e = await Assert.ThrowsAsync<ActionException>(() => _camera.SetAsync(null, "en", default));
        Assert.Equal("obs.camera-not-in-scene", e.Code);
    }

    [Fact]
    public async Task Windows_camera_back_on_refreshes_every_obs_camera_source()
    {
        _windows.Flip(false);
        await Task.Delay(800);
        Assert.Empty(_fake.SettingsSet); // nothing while it goes off
        _windows.Flip(true);
        await Until(() => _fake.SettingsSet.Distinct().Count() == 2, "both camera sources refreshed");
        Assert.Equal(["Old cam", "Webcam"], _fake.SettingsSet.Distinct().Order().ToArray());
    }

    [Fact]
    public async Task Camera_for_all_apps_toggles_windows_and_reads_its_state()
    {
        var plugin = new CameraPlugin(_windows);
        var state = new SystemStateProvider(_windows);
        var ctx = new StepContext { DeviceId = "d", KeyId = "k", Locale = "en", Log = NullLogger.Instance };
        Assert.Equal(true, state.Read(new StateRef("system.camera", null)));
        await plugin.ExecuteAsync(ctx, new JsonObject(), default);
        Assert.Equal(false, _windows.Allowed);
        Assert.Equal(false, state.Read(new StateRef("system.camera", null)));
        await plugin.ExecuteAsync(ctx, new JsonObject { ["action"] = "off" }, default);
        Assert.Equal(false, _windows.Allowed);
        await plugin.ExecuteAsync(ctx, new JsonObject { ["action"] = "on" }, default);
        Assert.Equal(true, _windows.Allowed);

        _windows.BlockedForPc = true;
        _windows.Flip(false);
        var e = await Assert.ThrowsAsync<ActionException>(() => plugin.ExecuteAsync(ctx, new JsonObject(), default));
        Assert.Equal("system.camera-pc-off", e.Code);

        _windows.Allowed = null; // this PC can't tell
        Assert.Equal(Unavailable.Value, state.Read(new StateRef("system.camera", null)));
        Assert.Null(state.Check(new StateRef("system.camera", null)));
        Assert.NotNull(state.Check(new StateRef("system.cameras", null)));
    }
}
