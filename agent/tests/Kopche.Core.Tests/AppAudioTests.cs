using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Config;
using Kopche.Core.Platform;
using Kopche.Core.State;
using Kopche.Plugins.Obs;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Kopche.Core.Tests;

/// <summary>M23: "Mute on stream" per program and "Create OBS audio sources for me" — against a fake OBS.</summary>
public sealed class AppAudioTests : IAsyncLifetime
{
    private FakeObsServer _fake = null!;
    private string _dir = null!;
    private ObsClient _obs = null!;
    private ObsSources _sources = null!;
    private ObsAppAudio _apps = null!;
    private ObsStateProvider _state = null!;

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
        _fake.Inputs["Desktop Audio"] = false;
        _fake.Kinds["Desktop Audio"] = ("wasapi_output_capture", new JsonObject());
        _fake.Global.Add("Desktop Audio"); // the second global = desktop1 in the fake
        _fake.Inputs["Game sound"] = false;
        _fake.Kinds["Game sound"] = (AppCapture.Kind, new JsonObject { ["window"] = "Fortnite:UnrealWindow:FortniteClient-Win64-Shipping.exe", ["priority"] = 2 });
        _fake.AddItem("Main", "Game sound");
        await _fake.StartAsync();
        _dir = Path.Combine(Path.GetTempPath(), "kopche-appaudio-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
        var options = new AgentOptions { ConfigDir = _dir, ObsPort = _fake.Port, ObsPassword = "secret", ObsRetry = TimeSpan.FromMilliseconds(200), ObsSceneCheck = TimeSpan.FromMilliseconds(200) };
        _obs = new ObsClient(options, NullLogger<ObsClient>.Instance);
        _sources = new ObsSources(_obs, options, NullLogger<ObsSources>.Instance);
        _apps = new ObsAppAudio(_obs, _sources, NullLogger<ObsAppAudio>.Instance);
        _state = new ObsStateProvider(_obs, new ObsSlots(_obs, options, NullLogger<ObsSlots>.Instance), null, _sources);
        await Until(() => _obs.IsConnected && _obs.Inputs != null && _obs.Scenes != null, "connected");
    }

    public async Task DisposeAsync()
    {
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

    [Theory]
    [InlineData("::Discord.exe", "Discord.exe")]
    [InlineData("Fortnite:UnrealWindow:FortniteClient-Win64-Shipping.exe", "FortniteClient-Win64-Shipping.exe")]
    [InlineData("a#3Ab:cls:odd#3Aname.exe", "odd:name.exe")]
    [InlineData("", null)]
    public void The_program_is_read_from_OBS_window_setting(string window, string? exe) => Assert.Equal(exe, AppCapture.ExeOf(window));

    [Theory]
    [InlineData("discord", "discord.exe")]
    [InlineData(@"C:\Program Files\VLC\vlc.EXE", "vlc.exe")]
    [InlineData("  Spotify.exe ", "Spotify.exe")]
    [InlineData("a|b", null)]
    [InlineData("", null)]
    public void Typed_or_browsed_names_become_exe_names(string typed, string? exe) => Assert.Equal(exe, AppCapture.Normal(typed));

    [Fact]
    public async Task Create_adds_a_source_per_program_in_every_scene_mutes_desktop_audio_and_undo_takes_it_back()
    {
        var created = await _apps.CreateAsync(["Discord", "Spotify.exe", "FortniteClient-Win64-Shipping.exe"], muteDesktop: true, "en", default);
        Assert.Equal(["Discord (app sound)", "Spotify (app sound)"], created); // the game has its own already
        Assert.Equal((AppCapture.Kind, "::Discord.exe", 2), (_fake.Kinds["Discord (app sound)"].Kind,
            _fake.Kinds["Discord (app sound)"].Settings["window"]!.GetValue<string>(), _fake.Kinds["Discord (app sound)"].Settings["priority"]!.GetValue<int>()));
        foreach (var scene in _fake.Scenes) Assert.Contains(_fake.Items[scene], i => i.Source == "Spotify (app sound)");
        Assert.True(_fake.Inputs["Desktop Audio"]); // muted, not removed
        await Until(() => _apps.SourceFor("discord.exe") == "Discord (app sound)", "the new source known by its program");
        await Until(() => _sources.Resolve("discord") == "Discord (app sound)", "Discord slot filled");
        Assert.Equal("Spotify (app sound)", _sources.Resolve("music"));

        Assert.True(await _apps.UndoAsync(default));
        Assert.False(_fake.Inputs.ContainsKey("Discord (app sound)"));
        Assert.False(_fake.Inputs.ContainsKey("Spotify (app sound)"));
        await Until(() => _apps.SourceFor("Discord.exe") == null, "Kopche sees the source is gone");
        Assert.False(_fake.Inputs["Desktop Audio"]);
        Assert.Null(_sources.Resolve("discord"));
        Assert.True(_fake.Inputs.ContainsKey("Game sound")); // not ours: untouched
        Assert.False(await _apps.UndoAsync(default));
    }

    [Fact]
    public async Task Mute_on_stream_mutes_only_that_programs_obs_source_and_the_state_comes_from_obs()
    {
        var mute = new ObsAppMutePlugin(_obs, _apps);
        Assert.Equal(false, await Read("obs.app.muted", "FortniteClient-Win64-Shipping.exe"));
        await mute.ExecuteAsync(null!, new JsonObject { ["app"] = "FortniteClient-Win64-Shipping.exe" }, default);
        Assert.True(_fake.Inputs["Game sound"]);
        Assert.False(_fake.Inputs["Desktop Audio"]);
        Assert.Equal(true, await Read("obs.app.muted", "FortniteClient-Win64-Shipping.exe"));
        await _fake.SetInputMuteAsync("Game sound", false); // unmuted in OBS by hand
        await Until(() => Equals(_state.Read(new StateRef("obs.app.muted", "FortniteClient-Win64-Shipping.exe")), false), "OBS's own change shown");

        // A program without its own source: grey key, and a tap says what to do.
        Assert.IsType<Unavailable>(_state.Read(new StateRef("obs.app.muted", "Discord.exe")));
        var e = await Assert.ThrowsAsync<ActionException>(() => mute.ExecuteAsync(null!, new JsonObject { ["app"] = "Discord.exe" }, default));
        Assert.Equal("obs.not-found", e.Code);
        Assert.Contains("Create OBS audio sources", e.Message);
    }

    private async Task<object?> Read(string name, string arg)
    {
        object? v = null;
        await Until(() => (v = _state.Read(new StateRef(name, arg))) is bool, $"{name}({arg})");
        return v;
    }
}
