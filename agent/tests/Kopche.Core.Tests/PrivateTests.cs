using System.Net;
using System.Net.Sockets;
using Kopche.Core.Actions;
using Kopche.Core.Config;
using Kopche.Core.Platform;
using Kopche.Core.State;
using Kopche.Plugins.Obs;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Kopche.Core.Tests;

/// <summary>M16 "Private from stream": source slots, Private chat, Work call, Hold to mute, the stream tile — against a fake OBS.</summary>
public sealed class PrivateTests : IAsyncLifetime
{
    private FakeObsServer _fake = null!;
    private string _dir = null!;
    private AgentOptions _options = null!;
    private ObsClient _obs = null!;
    private ObsSlots _slots = null!;
    private ObsSources _sources = null!;
    private ObsPrivate _private = null!;
    private ObsStateProvider _state = null!;
    private readonly FakeGroups _groups = new();

    /// <summary>Windows app groups: only "games" exists.</summary>
    private sealed class FakeGroups : IAudioGroups
    {
        public bool GamesMuted, Sticky;
        public int Sets;
        public event Action? Changed;
        public bool? IsMuted(string group) => group == "games" ? GamesMuted : null;
        public bool SetGroupMute(string group, bool? value, bool sticky)
        {
            Sets++;
            GamesMuted = value ?? !GamesMuted;
            Sticky = GamesMuted && sticky;
            Changed?.Invoke();
            return GamesMuted;
        }
        public void ByHand(bool muted) { GamesMuted = muted; Changed?.Invoke(); }
        public bool? HasApp(string group, string app) => group == "games" ? app.Equals("game.exe", StringComparison.OrdinalIgnoreCase) : null;
    }

    /// <summary>M32: what Talk tells "Game push-to-talk".</summary>
    private sealed class FakePtt : IGamePushToTalk
    {
        public readonly HashSet<string> PausedBy = [];
        public void SetPaused(string reason, bool paused) { if (paused) PausedBy.Add(reason); else PausedBy.Remove(reason); }
    }

    private readonly FakePtt _ptt = new();

    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-06T20:00:00Z"));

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
        _fake.Inputs["Discord"] = false;
        _fake.Inputs["Game audio"] = false;
        _fake.Inputs["Desktop Audio"] = false;
        _fake.Global.Add("Desktop Audio");
        _fake.AddItem("Main", "Webcam");
        _fake.AddItem("Main", "Game audio");
        _fake.AddItem("Main", "Discord");
        _fake.AddItem("Main", "Private sign", enabled: false);
        _fake.AddItem("BRB", "Webcam");
        _fake.AddItem("BRB", "BRB picture");
        await _fake.StartAsync();
        _dir = Path.Combine(Path.GetTempPath(), "kopche-private-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
        _options = new AgentOptions { ConfigDir = _dir, ObsPort = _fake.Port, ObsPassword = "secret", ObsRetry = TimeSpan.FromMilliseconds(200), ObsSceneCheck = TimeSpan.FromMilliseconds(200) };
        Start();
        await Until(() => _obs.IsConnected && _obs.Inputs != null && _obs.ProgramItems != null, "connected with sources");
        _slots.SetScene("brb", "BRB");
        _sources.Set("mic", "Mic/Aux");
        _sources.Set("discord", "Discord");
        _sources.Set("game", "Game audio");
        _sources.Set("camera", "Webcam");
        _sources.Set("overlay", "Private sign");
    }

    private void Start()
    {
        _obs = new ObsClient(_options, NullLogger<ObsClient>.Instance);
        _slots = new ObsSlots(_obs, _options, NullLogger<ObsSlots>.Instance);
        _sources = new ObsSources(_obs, _options, NullLogger<ObsSources>.Instance);
        _private = new ObsPrivate(_obs, _sources, _slots, _options, NullLogger<ObsPrivate>.Instance, _time, _groups, _ptt);
        _state = new ObsStateProvider(_obs, _slots, _private, _sources);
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

    private object? Read(string name, string? arg = null) => _state.Read(new StateRef(name, arg));

    [Fact]
    public async Task Private_chat_mutes_in_obs_shows_the_sign_and_undoes_exactly_that()
    {
        await _fake.SetInputMuteAsync("Discord", true); // Discord was already muted by hand
        await Until(() => _obs.InputMuted.TryGetValue("Discord", out var d) && d, "discord muted seen");
        Assert.Equal(false, Read("obs.private", "chat"));

        await _private.ToggleChatAsync(discord: true, overlay: true, "en", default);
        Assert.True(_fake.Inputs["Mic/Aux"]);
        Assert.True(_fake.ItemOn("Main", "Private sign"));
        Assert.Equal(true, Read("obs.private", "chat"));
        Assert.Equal(["Mic/Aux"], _private.Get("chat")!.Muted); // Discord was not changed, so it is not put back

        await _private.ToggleChatAsync(true, true, "en", default);
        Assert.False(_fake.Inputs["Mic/Aux"]);
        Assert.True(_fake.Inputs["Discord"]); // still muted, as the person left it
        Assert.False(_fake.ItemOn("Main", "Private sign"));
        Assert.Equal(false, Read("obs.private", "chat"));
    }

    [Fact]
    public async Task Work_call_goes_to_brb_hides_the_camera_and_comes_back()
    {
        await _private.ToggleCallAsync(brb: true, camera: true, "en", default);
        Assert.Equal("BRB", _fake.Scene);
        Assert.True(_fake.Inputs["Mic/Aux"]);
        Assert.False(_fake.ItemOn("Main", "Webcam"));
        Assert.False(_fake.ItemOn("BRB", "Webcam"));
        Assert.Equal(true, Read("obs.private", "call"));

        await _private.ToggleCallAsync(true, true, "en", default);
        Assert.Equal("Main", _fake.Scene);
        Assert.False(_fake.Inputs["Mic/Aux"]);
        Assert.True(_fake.ItemOn("Main", "Webcam"));
        Assert.True(_fake.ItemOn("BRB", "Webcam"));
        Assert.Equal(false, Read("obs.private", "call"));
    }

    [Fact]
    public async Task A_mode_survives_a_restart_and_ends_when_put_back_by_hand()
    {
        await _private.ToggleChatAsync(false, false, "en", default);
        _state.Dispose(); _obs.Dispose();
        Start();
        await Until(() => _obs.IsConnected, "reconnected");
        Assert.True(_private.IsOn("chat")); // remembered in private-modes.json
        _ = Read("obs.private", "chat");
        await _fake.SetInputMuteAsync("Mic/Aux", false); // unmuted in OBS by hand
        await Until(() => !_private.IsOn("chat"), "mode ended by hand");
    }

    [Fact]
    public async Task Hold_mutes_while_held_and_only_unmutes_what_it_muted()
    {
        await _private.HoldAsync("cough", down: true, "en", default);
        Assert.True(_fake.Inputs["Mic/Aux"]);
        Assert.Equal(true, Read("obs.private", "hold"));
        await _private.HoldAsync("cough", down: false, "en", default);
        Assert.False(_fake.Inputs["Mic/Aux"]);
        Assert.Equal(false, Read("obs.private", "hold"));

        await _fake.SetInputMuteAsync("Mic/Aux", true); // muted already: holding changes nothing, letting go neither
        await Until(() => _obs.InputMuted.TryGetValue("Mic/Aux", out var m) && m, "mute seen");
        await _private.HoldAsync("cough", true, "en", default);
        await _private.HoldAsync("cough", false, "en", default);
        Assert.True(_fake.Inputs["Mic/Aux"]);
    }

    [Fact]
    public async Task Keys_are_grey_with_a_reason_when_obs_is_closed_or_a_source_is_missing()
    {
        _sources.Set("mic", null);
        Assert.Same(Unavailable.Value, Read("obs.private", "chat"));
        Assert.Equal("!", Read("obs.private.warning", "chat"));
        var e = await Assert.ThrowsAsync<ActionException>(() => _private.ToggleChatAsync(true, true, "bg", default));
        Assert.Equal("obs.source-not-set", e.Code);
        Assert.Contains("Микрофон", e.Message);

        _sources.Set("mic", "Mic/Aux");
        Assert.Equal(false, Read("obs.private", "chat"));
        Assert.Null(Read("obs.private.warning", "chat"));
        await _fake.StopAsync();
        await Until(() => !_obs.IsConnected, "OBS closed");
        Assert.Same(Unavailable.Value, Read("obs.private", "chat"));
        Assert.Null(Read("obs.private.warning", "chat")); // grey says enough; no "!" while OBS is closed
        await Assert.ThrowsAsync<ActionException>(() => _private.ToggleCallAsync(true, true, "en", default));
    }

    [Fact]
    public async Task Reminder_pulse_after_the_minutes_set()
    {
        await _private.ToggleChatAsync(false, false, "en", default);
        Assert.Equal(false, Read("obs.private.long", "chat|5"));
        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(true, Read("obs.private.long", "chat|5"));
        Assert.Equal(false, Read("obs.private.long", "chat|0")); // 0 = never
    }

    [Fact]
    public async Task Stream_tile_reads_what_obs_sends_out()
    {
        await Until(() => Read("obs.stream.hears") is string s && s.Contains("mic:"), "tile ready");
        Assert.Equal("mic:1,sports_esports:1,headset_mic:1,videocam:1", Read("obs.stream.hears"));
        await _private.ToggleChatAsync(true, false, "en", default);
        await Until(() => Read("obs.stream.hears") as string == "mic:0,sports_esports:1,headset_mic:0,videocam:1", "chat crosses out mic + discord");
        await _private.ToggleChatAsync(true, false, "en", default);
        await _fake.SwitchSceneAsync("BRB"); // BRB has no game or Discord item
        await Until(() => Read("obs.stream.hears") as string == "mic:1,sports_esports:0,headset_mic:0,videocam:1", "BRB scene items");
    }

    [Fact]
    public async Task A_source_renamed_in_obs_is_followed()
    {
        await _fake.RenameInputAsync("Discord", "Voice chat");
        await Until(() => _sources.Get("discord").Source == "Voice chat", "slot follows the rename");
        Assert.True(_sources.Found("discord"));
    }

    [Fact]
    public async Task Talk_mutes_the_mic_in_obs_and_the_games_in_windows_and_undoes_exactly_that()
    {
        Assert.Equal(false, Read("obs.private", "talk"));
        await _private.ToggleTalkAsync("games", "en", default);
        Assert.True(_fake.Inputs["Mic/Aux"]);
        Assert.True(_groups.GamesMuted);
        Assert.True(_groups.Sticky); // a game started later is quiet too
        Assert.Equal(true, Read("obs.private", "talk"));
        Assert.Equal("games", _private.Get("talk")!.Group);

        await _private.ToggleTalkAsync("games", "en", default);
        Assert.False(_fake.Inputs["Mic/Aux"]);
        Assert.False(_groups.GamesMuted);
        Assert.Equal(false, Read("obs.private", "talk"));
    }

    [Fact]
    public async Task Talk_leaves_games_muted_by_hand_alone_and_an_unknown_group_is_an_error()
    {
        _groups.ByHand(true); // the person had muted the games already
        await _private.ToggleTalkAsync("games", "en", default);
        Assert.Null(_private.Get("talk")!.Group); // Talk did not change them, so it does not put them back
        await _private.ToggleTalkAsync("games", "en", default);
        Assert.True(_groups.GamesMuted);
        Assert.False(_fake.Inputs["Mic/Aux"]);

        var e = await Assert.ThrowsAsync<ActionException>(() => _private.ToggleTalkAsync("nope", "en", default));
        Assert.Equal("audio.group-not-found", e.Code);
        Assert.False(_fake.Inputs["Mic/Aux"]); // nothing changed
        Assert.Equal(false, Read("obs.private", "talk"));
    }

    [Fact]
    public async Task Talk_ends_by_itself_when_mic_and_games_are_put_back_by_hand()
    {
        await _private.ToggleTalkAsync("games", "en", default);
        await _fake.SetInputMuteAsync("Mic/Aux", false);
        await Task.Delay(300);
        Assert.Equal(true, Read("obs.private", "talk")); // the games are still quiet
        _groups.ByHand(false);
        await Until(() => Read("obs.private", "talk") is false, "talk ended by hand");
        Assert.Equal(1, _groups.Sets); // only Talk's own mute: nothing was undone twice
    }

    [Fact]
    public async Task Talk_pauses_game_push_to_talk_and_resumes_it_also_after_a_restart()
    {
        Assert.Empty(_ptt.PausedBy);
        await _private.ToggleTalkAsync("games", "en", default);
        Assert.Contains("talk", _ptt.PausedBy); // the party stops hearing you

        _state.Dispose();
        _obs.Dispose(); // Kopche restarts while Talk is on: it is still paused
        _ptt.PausedBy.Clear();
        Start();
        Assert.Contains("talk", _ptt.PausedBy);
        await Until(() => _obs.IsConnected && _obs.Inputs != null, "connected again");

        await _private.ToggleTalkAsync("games", "en", default);
        Assert.Empty(_ptt.PausedBy); // Talk off: held again
    }
}
