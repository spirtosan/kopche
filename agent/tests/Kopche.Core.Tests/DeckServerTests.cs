using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Kopche.Core.Config;
using Kopche.Core.Hosting;
using Kopche.Core.Layout;
using Kopche.Core.Platform;
using Kopche.Core.Protocol;
using Kopche.Plugins.Builtin;
using Kopche.Plugins.Obs;
using Microsoft.Extensions.DependencyInjection;

namespace Kopche.Core.Tests;

/// <summary>Real Kestrel server + real WebSocket client. Every message the agent sends is schema-validated.</summary>
public sealed class DeckServerTests : IAsyncLifetime
{
    private AgentHost _host = null!;
    private string _configDir = null!;
    private readonly FakeAudioService _audio = new();
    private readonly FakeProcessService _processes = new();
    private readonly FakeSystemService _system = new();
    private readonly FakeInputService _input = new();
    private readonly FakeForeground _foreground = new();
    private readonly FakeHeldKeys _held = new();
    private FakeObsServer _obs = null!;
    private readonly FakeChatConnection _chat = new();

    public async Task InitializeAsync()
    {
        _obs = new FakeObsServer(FreePort());
        await _obs.StartAsync();
        _configDir = Path.Combine(Path.GetTempPath(), "kopche-test-" + Guid.NewGuid().ToString("N")[..8]);
        var options = new AgentOptions
        {
            ConfigDir = _configDir,
            Port = FreePort(),
            TestEndpoint = true,
            TestPort = FreePort(),
            BindAddress = "127.0.0.1",
            HeartbeatIntervalMs = 500,
            HeartbeatTimeoutMs = 1500, // slack for slow CI machines: a deck is dropped after 3*500+1500 ms of silence
            HandshakeTimeout = TimeSpan.FromSeconds(1),
            Mdns = false,
            AutoAdbReverse = false,
            ObsPort = _obs.Port,
            ObsPassword = "secret",
            ObsRetry = TimeSpan.FromMilliseconds(200),
            ObsSceneCheck = TimeSpan.FromMilliseconds(200),
        };
        options.SeedDefaults(Path.Combine(Schemas.RepoRoot, "config-examples"));
        _host = AgentHost.Create(options, services: s => s
            .AddSingleton<IAudioService>(_audio)
            .AddSingleton<IProcessService>(_processes)
            .AddSingleton<ISystemService>(_system)
            .AddSingleton<IInputService>(_input)
            .AddSingleton<IForegroundWatcher>(_foreground)
            .AddSingleton<IHeldKeys>(_held)
            .AddSingleton<Kopche.Core.Chat.IChatConnection>(_chat) // M27: never the real Twitch in tests
            .AddSingleton<Kopche.Core.Actions.IOptionsSource>(new FakeApps()) // before the built-in list: first id wins
            .AddBuiltinPlugins()
            .AddObsPlugins());
        await _host.StartAsync();
        await WaitUntilAsync(() => Obs.IsConnected, "fake OBS connected");
        // Scene keys are made a moment after connecting (scene list → layout); slow CI machines must not start earlier.
        await WaitUntilAsync(() => !LayoutJson.Contains("\"generate\""), "OBS scene keys in the layout");
        await WaitUntilAsync(() => _host.Server.Layout.Keys.ContainsKey("obs-scene-u-main"), "the agent to reload the layout");
        // ...and no more reloads on the way (a late one would reach the first test deck as an extra layout message).
        for (var rev = -1; rev != _host.Server.LayoutRev; await Task.Delay(500)) rev = _host.Server.LayoutRev; // > the 300 ms file-watch debounce
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        await _obs.DisposeAsync();
        try { Directory.Delete(_configDir, true); } catch { /* best effort */ }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private readonly Dictionary<string, (string id, string token)> _creds = new();

    private static readonly DeviceInfo Redmi = new("Xiaomi", "25080RABDG", 36, "16");
    private static readonly ScreenInfo RedmiScreen = new(1280, 2772, 480, "portrait");

    internal static string SecretOf(string uri) => System.Web.HttpUtility.ParseQueryString(new Uri(uri).Query)["s"]!;

    private async Task<TestDeck> OpenAsync()
    {
        var deck = new TestDeck();
        await deck.Socket.ConnectAsync(new Uri($"ws://127.0.0.1:{_host.Port}/deck"), CancellationToken.None);
        var hello = await deck.ReceiveAsync<HelloMessage>();
        Assert.Equal(new[] { 1 }, hello.Protocols);
        Assert.Equal(_host.Options.AgentId, hello.AgentId);
        return deck;
    }

    private async Task<PairOkMessage> PairAsync(TestDeck deck, string? secret = null)
    {
        secret ??= SecretOf(_host.Server.CreatePairingOffer().Uri);
        await deck.SendAsync(new PairRequestMessage { PairingSecret = secret, AppVersion = "0.1.0", Protocol = 1, Device = Redmi, Screen = RedmiScreen, SuggestedName = "Redmi" });
        return await deck.ReceiveAsync<PairOkMessage>();
    }

    /// <summary>Opens a socket, pairs (first time per name), authenticates, reads layout + snapshot.</summary>
    private async Task<TestDeck> ConnectAsync(string name = "deck1", bool auth = true)
    {
        var deck = await OpenAsync();
        if (!auth) return deck;
        if (!_creds.TryGetValue(name, out var c))
        {
            var ok = await PairAsync(deck);
            c = (ok.DeviceId, ok.Token);
            _creds[name] = c;
        }
        deck.DeviceId = c.id;
        await deck.SendAsync(new AuthMessage
        {
            DeviceId = c.id, Token = c.token, AppVersion = "0.1.0", Protocol = 1,
            Device = Redmi,
            Screen = RedmiScreen,
            Transport = "usb", Locale = "bg",
        });
        await deck.ReceiveAsync<AuthOkMessage>();
        deck.Layout = await deck.ReceiveAsync<LayoutMessage>();
        deck.Snapshot = await deck.ReceiveAsync<StateSnapshotMessage>();
        return deck;
    }

    [Fact]
    public async Task Handshake_sends_layout_and_snapshot_for_the_device_grid()
    {
        using var deck = await ConnectAsync();
        Assert.Equal(new Grid(3, 5), deck.Layout!.Grid);
        Assert.Equal(["work", "gaming", "stream"], deck.Layout.Profiles.Select(p => p.Id));
        Assert.Equal("Работа", deck.Layout.Profiles[0].Name);
        Assert.Equal("off", deck.Snapshot!.Keys["mic"].Look);
    }

    [Fact]
    public async Task When_a_phone_connects_the_tray_count_already_includes_it()
    {
        // The tray counts the phones when SessionsChanged fires; the new phone must already be in the count then
        // (it once read "No decks connected" while a deck was connected).
        var counts = new System.Collections.Concurrent.ConcurrentQueue<int>();
        _host.Server.SessionsChanged += () => counts.Enqueue(_host.Server.ConnectedDeviceIds.Count);
        using var deck = await ConnectAsync();
        Assert.Contains(1, counts);
        Assert.Single(_host.Server.ConnectedDeviceIds);
    }

    // ---------- M3: real actions + truth ----------

    private static PressMessage Press(string id, string key, string kind = "tap") =>
        new() { Id = id, KeyId = key, ProfileId = "work", PageId = "p1", Kind = kind, Ts = 1 };

    [Fact]
    public async Task Mic_press_really_mutes_and_the_red_look_arrives_before_done()
    {
        using var deck = await ConnectAsync();
        await deck.SendAsync(Press("p-1", "mic"));

        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" });
        Assert.Equal("pending", Assert.IsType<ActionStatusMessage>(msgs[0]).Status);
        var update = msgs.OfType<StateUpdateMessage>().Single(u => u.Keys?.ContainsKey("mic") == true);
        Assert.Equal("on", update.Keys!["mic"]!.Look);
        Assert.True(msgs.IndexOf(update) < msgs.Count - 1, "state-update must come before done (toggle haptic fires on it)");
        Assert.True(_audio.GetEndpoint("mic")!.Muted);

        var step = (await GetEventsAsync()).Single(e => e["kind"]!.GetValue<string>() == "step-resolved");
        Assert.Equal("on", step["data"]!["branch"]!.GetValue<string>());
        Assert.Equal("audio.mute", step["data"]!["do"]!.GetValue<string>());

        // Second tap: live state says muted → "off" branch → unmuted.
        await deck.SendAsync(Press("p-2", "mic"));
        msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" });
        Assert.Equal("off", msgs.OfType<StateUpdateMessage>().Single().Keys!["mic"]!.Look);
        Assert.False(_audio.GetEndpoint("mic")!.Muted);
    }

    [Fact]
    public async Task Headset_button_mute_turns_the_key_red_without_a_press()
    {
        using var deck = await ConnectAsync();
        _audio.ExternalMute("mic", true);
        var update = await deck.ReceiveAsync<StateUpdateMessage>();
        Assert.Equal(deck.Snapshot!.Seq + 1, update.Seq);
        Assert.Equal("on", update.Keys!["mic"]!.Look);

        // mute_both is red only when both are muted
        Assert.Equal("off", _host.Server.State.Get("mute_both")!.Look);
        _audio.ExternalMute("speakers", true);
        var both = await deck.ReceiveUntilAsync(m => m is StateUpdateMessage u && u.Keys!.ContainsKey("mute_both"));
        Assert.Equal("on", ((StateUpdateMessage)both[^1]).Keys!["mute_both"]!.Look);

        // A tap now takes the "off" branch: the deck's look is not what decides, the real state is.
        await deck.SendAsync(Press("p-3", "mic"));
        await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" });
        Assert.False(_audio.GetEndpoint("mic")!.Muted);
    }

    [Fact]
    public async Task Unplugged_mic_shows_unavailable_and_a_tap_explains_why()
    {
        using var deck = await ConnectAsync();
        _audio.Unplug("mic");
        var update = await deck.ReceiveAsync<StateUpdateMessage>();
        Assert.Equal("unavailable", update.Keys!["mic"]!.Look);

        await deck.SendAsync(Press("p-4", "mic"));
        var error = (ActionStatusMessage)(await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "error" }))[^1];
        Assert.Equal(("audio.no-device", 1, "audio.mute"), (error.Error!.Code, error.Error.Step, error.Error.Action));
        Assert.StartsWith("Няма аудио устройство", error.Error.Message); // deck locale is bg
    }

    [Fact]
    public async Task Dry_run_resolves_steps_but_changes_nothing()
    {
        _host.Options.DryRun = true;
        using var deck = await ConnectAsync();
        await deck.SendAsync(Press("p-5", "mic"));
        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" });
        Assert.Empty(msgs.OfType<StateUpdateMessage>());
        Assert.Equal(0, _audio.SetMuteCalls);
        await deck.SendAsync(Press("p-6", "lock"));
        await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" });
        Assert.Equal(0, _system.Locks);
        var steps = (await GetEventsAsync()).Where(e => e["kind"]!.GetValue<string>() == "step-resolved").ToList();
        Assert.All(steps, s => Assert.True(s["data"]!["dryRun"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task Multi_step_key_reports_progress_and_running()
    {
        using var deck = await ConnectAsync();
        await deck.SendAsync(Press("p-7", "mute_both"));
        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" });
        var statuses = msgs.OfType<ActionStatusMessage>().Select(s => s.Status == "running" ? $"running {s.Step}/{s.Steps}" : s.Status).ToList();
        Assert.Equal(["pending", "running 1/2", "running 2/2", "done"], statuses);
        Assert.Equal(2, msgs.OfType<ActionStatusMessage>().Last().Steps);
        var looks = msgs.OfType<StateUpdateMessage>().Where(u => u.Keys!.ContainsKey("mute_both")).Select(u => u.Keys!["mute_both"]).ToList();
        Assert.Contains(looks, k => k!.Running == true);
        Assert.Equal(("on", (bool?)null), (looks[^1]!.Look, looks[^1]!.Running));
        Assert.True(_audio.GetEndpoint("mic")!.Muted && _audio.GetEndpoint("speakers")!.Muted);
    }

    [Fact]
    public async Task App_toggle_launches_then_closes_and_turns_green_while_running()
    {
        using var deck = await ConnectAsync();
        Assert.Equal("off", deck.Snapshot!.Keys["ahk"].Look);
        await deck.SendAsync(new PressMessage { Id = "p-8", KeyId = "ahk", ProfileId = "work", PageId = "p1", FolderId = "apps", Kind = "tap", Ts = 1 });
        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" });
        Assert.Equal("on", msgs.OfType<StateUpdateMessage>().Last().Keys!["ahk"]!.Look);
        var launched = Assert.Single(_processes.Launched);
        Assert.EndsWith("my-script.ahk", launched.Path);
        Assert.Equal(Kopche.Core.Platform.WindowMode.Hidden, launched.Window);

        await deck.SendAsync(new PressMessage { Id = "p-9", KeyId = "ahk", ProfileId = "work", PageId = "p1", FolderId = "apps", Kind = "tap", Ts = 2 });
        msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" });
        Assert.DoesNotContain("AutoHotkey64", _processes.Running);
    }

    // ---------- M6: auto profile ----------

    private const string Fortnite = "FortniteClient-Win64-Shipping.exe";

    /// <summary>Everything the deck receives up to the answer to a ping (so "nothing arrived" can be checked).</summary>
    private static async Task<List<Message>> DrainAsync(TestDeck deck)
    {
        await deck.SendAsync(new PingMessage("drain", 1, 0));
        return await deck.ReceiveUntilAsync(m => m is PongMessage { Id: "drain" });
    }

    /// <summary>"Follow the app in front" is Off by default; the tests that need it turn it on like the phone does.</summary>
    private static async Task FollowAppsAsync(TestDeck deck)
    {
        await deck.SendAsync(new DeviceSettingsMessage(AutoProfile: true));
        Assert.True(((StateSnapshotMessage)(await deck.ReceiveUntilAsync(m => m is StateSnapshotMessage))[^1]).Agent!.ProfileAuto);
    }

    [Fact]
    public async Task Following_the_app_in_front_is_off_for_a_new_deck()
    {
        _foreground.Set(Fortnite);
        using var deck = await ConnectAsync("fresh");
        Assert.False(deck.Snapshot!.Agent!.ProfileAuto);
        Assert.Equal("work", deck.Layout!.Active.ProfileId); // the game is in front, but the deck opens on its first tab
        _foreground.Set("obs64.exe");
        Assert.DoesNotContain(await DrainAsync(deck), m => m is NavigateMessage);
    }

    [Fact]
    public async Task The_app_in_front_switches_the_deck_to_its_profile()
    {
        using var deck = await ConnectAsync();
        await FollowAppsAsync(deck);
        _foreground.Set(Fortnite);
        var nav = (NavigateMessage)(await deck.ReceiveUntilAsync(m => m is NavigateMessage))[^1];
        Assert.Equal(("gaming", "auto-profile"), (nav.ProfileId, nav.Reason));

        _foreground.Set("notepad.exe"); // not listed: stay (no revert in this profile)
        Assert.DoesNotContain(await DrainAsync(deck), m => m is NavigateMessage);

        _foreground.Set("OBS64.EXE"); // any case, the PC's own spelling
        nav = (NavigateMessage)(await deck.ReceiveUntilAsync(m => m is NavigateMessage))[^1];
        Assert.Equal("stream", nav.ProfileId);
    }

    [Fact]
    public async Task A_deck_can_turn_auto_profile_off_and_a_new_deck_starts_on_the_app_profile()
    {
        using (var first = await ConnectAsync("auto")) await FollowAppsAsync(first); // kept on the PC
        _foreground.Set(Fortnite);
        using (var deck = await ConnectAsync("auto"))
        {
            Assert.Equal("gaming", deck.Layout!.Active.ProfileId); // opened while the game is in front
            await deck.SendAsync(new DeviceSettingsMessage(AutoProfile: false));
            var msgs = await deck.ReceiveUntilAsync(m => m is StateSnapshotMessage);
            Assert.Equal("work", msgs.OfType<LayoutMessage>().Single().Active.ProfileId);
            Assert.False(((StateSnapshotMessage)msgs[^1]).Agent!.ProfileAuto);
            _foreground.Set("obs64.exe");
            Assert.DoesNotContain(await DrainAsync(deck), m => m is NavigateMessage);
        }
        using var again = await ConnectAsync("auto");
        Assert.False(again.Snapshot!.Agent!.ProfileAuto); // kept on the PC
    }

    [Fact]
    public async Task Revert_goes_back_to_the_first_tab_when_the_app_leaves_the_front()
    {
        var layout = JsonNode.Parse("""
        { "name": "t", "profiles": [
            { "id": "a", "name": "A", "pages": [{ "id": "p1", "keys": ["k"] }] },
            { "id": "g", "name": "G", "autoSwitch": { "processes": ["game.exe"], "revert": true }, "pages": [{ "id": "p1", "keys": ["k"] }] } ],
          "keys": { "k": { "label": "K", "actions": [] } } }
        """)!.AsObject();
        _host.Server.ReplaceLayout(LayoutConfig.FromJson(layout, new Dictionary<string, JsonObject>()));
        using var deck = await ConnectAsync();
        await FollowAppsAsync(deck);
        _foreground.Set("game.exe");
        Assert.Equal("g", ((NavigateMessage)(await deck.ReceiveUntilAsync(m => m is NavigateMessage))[^1]).ProfileId);
        _foreground.Set("explorer.exe");
        Assert.Equal("a", ((NavigateMessage)(await deck.ReceiveUntilAsync(m => m is NavigateMessage))[^1]).ProfileId);
    }

    [Fact]
    public async Task A_deck_chooses_to_go_back_or_stay_when_the_app_leaves_the_front()
    {
        using var deck = await ConnectAsync();
        await FollowAppsAsync(deck);
        Assert.False(deck.Snapshot!.Agent!.ProfileAutoBack); // example layout: no profile reverts
        await deck.SendAsync(new DeviceSettingsMessage(AutoProfileBack: true));
        Assert.True(((StateSnapshotMessage)(await deck.ReceiveUntilAsync(m => m is StateSnapshotMessage))[^1]).Agent!.ProfileAutoBack);

        _foreground.Set("obs64.exe");
        Assert.Equal("stream", ((NavigateMessage)(await deck.ReceiveUntilAsync(m => m is NavigateMessage))[^1]).ProfileId);
        _foreground.Set("explorer.exe"); // back to the first tab
        Assert.Equal("work", ((NavigateMessage)(await deck.ReceiveUntilAsync(m => m is NavigateMessage))[^1]).ProfileId);

        await deck.SendAsync(new DeviceSettingsMessage(AutoProfileBack: false));
        await deck.ReceiveUntilAsync(m => m is StateSnapshotMessage);
        _foreground.Set("obs64.exe");
        await deck.ReceiveUntilAsync(m => m is NavigateMessage);
        _foreground.Set("explorer.exe"); // stays on Stream now
        Assert.DoesNotContain(await DrainAsync(deck), m => m is NavigateMessage);
    }

    // ---------- M8: PC editor ----------

    private HttpClient PcEditor(bool withSecret = true)
    {
        var url = new Uri(_host.EditorUrl!);
        var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{url.Port}") };
        if (withSecret) http.DefaultRequestHeaders.Add(Kopche.Core.Editor.EditorWeb.SecretHeader, url.Fragment.TrimStart('#'));
        return http;
    }

    private static async Task<JsonNode> PcEditAsync(HttpClient http, string json)
    {
        var r = await http.PostAsync("/edit/api/editor?locale=en", new StringContent(json, Encoding.UTF8, "application/json"));
        r.EnsureSuccessStatusCode();
        return JsonNode.Parse(await r.Content.ReadAsStringAsync())!;
    }

    [Fact]
    public async Task Pc_editor_page_is_served_on_loopback_and_its_api_needs_the_secret()
    {
        Assert.NotNull(_host.EditorUrl);
        Assert.NotEqual(_host.Port, _host.EditorPort);
        using var http = PcEditor();
        var page = await http.GetStringAsync("/edit");
        Assert.Contains("<script src=\"/edit/app.js\">", page);
        Assert.Contains("X-Kopche-Editor", await http.GetStringAsync("/edit/app.js"));
        Assert.True((await http.GetByteArrayAsync("/edit/symbols.ttf")).Length > 100_000);
        Assert.Contains("\nmic_off", await http.GetStringAsync("/edit/symbols.txt"));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/edit/secrets.json")).StatusCode);

        using var stranger = PcEditor(withSecret: false);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/edit/api/state")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsync("/edit/api/editor", new StringContent("{}"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsync("/edit/api/undo", null)).StatusCode);

        // Not on the deck port (that one is open to the network).
        using var deckPort = new HttpClient();
        Assert.Equal(HttpStatusCode.NotFound, (await deckPort.GetAsync($"http://127.0.0.1:{_host.Port}/edit")).StatusCode);

        var state = JsonNode.Parse(await http.GetStringAsync("/edit/api/state?grid=6x4&locale=bg"))!;
        Assert.Equal("6x4", state["grid"]!.GetValue<string>());
        Assert.Equal(6, state["layout"]!["grid"]!["cols"]!.GetValue<int>());
        Assert.Equal("Работа", state["layout"]!["profiles"]![0]!["name"]!.GetValue<string>());
        var rev = state["rev"]!.GetValue<int>();
        var same = JsonNode.Parse(await http.GetStringAsync($"/edit/api/state?since={rev}"))!;
        Assert.Null(same["layout"]); // nothing new: short answer
    }

    [Fact]
    public async Task A_key_made_on_the_pc_reaches_the_phone_and_undo_takes_it_back()
    {
        using var deck = await ConnectAsync();
        using var http = PcEditor();
        var add = await PcEditAsync(http, """{"type":"editor","v":1,"id":"pc-1","op":"add","profileId":"work","pageId":"p1","key":{"label":"Next","icon":"skip_next","action":{"do":"media.next"}}}""");
        Assert.True(add["ok"]!.GetValue<bool>(), add.ToJsonString());
        var keyId = add["data"]!["keyId"]!.GetValue<string>();
        var layout = (LayoutMessage)(await deck.ReceiveUntilAsync(m => m is LayoutMessage))[^1];
        Assert.Contains(layout.Profiles[0].Pages.SelectMany(p => p.Keys), k => k.Id == keyId && k.Label == "Next");

        var bad = await PcEditAsync(http, """{"type":"editor","v":1,"id":"pc-2","op":"add","profileId":"work","pageId":"p1","key":{"action":{"do":"url.open"}}}""");
        Assert.Equal("params.invalid", bad["error"]!["code"]!.GetValue<string>());

        Assert.Equal(1, JsonNode.Parse(await http.GetStringAsync("/edit/api/state"))!["undo"]!.GetValue<int>());
        var undo = JsonNode.Parse(await (await http.PostAsync("/edit/api/undo?locale=en", null)).Content.ReadAsStringAsync())!;
        Assert.True(undo["ok"]!.GetValue<bool>());
        Assert.Equal("add", undo["data"]!["undone"]!.GetValue<string>());
        layout = (LayoutMessage)(await deck.ReceiveUntilAsync(m => m is LayoutMessage))[^1];
        Assert.DoesNotContain(layout.Profiles[0].Pages.SelectMany(p => p.Keys), k => k.Id == keyId);
        Assert.DoesNotContain(keyId, LayoutJson);

        var again = JsonNode.Parse(await (await http.PostAsync("/edit/api/undo?locale=en", null)).Content.ReadAsStringAsync())!;
        Assert.Equal("edit.nothing-to-undo", again["error"]!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Pc_editor_sets_which_programs_open_a_tab_and_undo_takes_it_back()
    {
        using var deck = await ConnectAsync();
        await FollowAppsAsync(deck);
        using var http = PcEditor();
        var get = await PcEditAsync(http, """{"type":"editor","v":1,"id":"pc-1","op":"section","source":"tabs.apps"}""");
        Assert.True(get["ok"]!.GetValue<bool>(), get.ToJsonString());
        var tabs = get["data"]!["tabs"]!.AsArray();
        Assert.Equal(["ms-teams.exe", "Teams.exe"], tabs.Single(t => t!["id"]!.GetValue<string>() == "work")!["apps"]!.AsArray().Select(a => a!.GetValue<string>()));
        Assert.NotNull(get["data"]!["running"]);

        // A path and a name without ".exe" are cleaned; OBS leaves the Stream tab (one program opens one tab).
        var set = await PcEditAsync(http, """{"type":"editor","v":1,"id":"pc-2","op":"section-change","source":"tabs.apps","change":{"action":"set","profileId":"gaming","apps":["C:\\Games\\RocketLeague.exe","obs64","OBS64.exe"]}}""");
        Assert.True(set["ok"]!.GetValue<bool>(), set.ToJsonString());
        Assert.Equal(["RocketLeague.exe", "obs64.exe"], set["data"]!["apps"]!.AsArray().Select(a => a!.GetValue<string>()));
        var file = JsonNode.Parse(LayoutJson)!["profiles"]!.AsArray();
        Assert.Null(file.Single(p => p!["id"]!.GetValue<string>() == "stream")!["autoSwitch"]);
        Assert.Equal(2, file.Single(p => p!["id"]!.GetValue<string>() == "gaming")!["autoSwitch"]!["processes"]!.AsArray().Count);

        // The deck follows the new list once the PC has read the file again.
        for (var i = 0; i < 50 && _host.Server.AutoProfileFor("obs64.exe")?.Id != "gaming"; i++) await Task.Delay(100);
        _foreground.Set("obs64.exe");
        Assert.Equal("gaming", ((NavigateMessage)(await deck.ReceiveUntilAsync(m => m is NavigateMessage))[^1]).ProfileId);

        var bad = await PcEditAsync(http, """{"type":"editor","v":1,"id":"pc-3","op":"section-change","source":"tabs.apps","change":{"action":"set","profileId":"gaming","apps":["a|b.exe"]}}""");
        Assert.Equal("edit.invalid", bad["error"]!["code"]!.GetValue<string>());

        var undo = JsonNode.Parse(await (await http.PostAsync("/edit/api/undo?locale=en", null)).Content.ReadAsStringAsync())!;
        Assert.True(undo["ok"]!.GetValue<bool>(), undo.ToJsonString());
        file = JsonNode.Parse(LayoutJson)!["profiles"]!.AsArray();
        Assert.Equal("obs64.exe", file.Single(p => p!["id"]!.GetValue<string>() == "stream")!["autoSwitch"]!["processes"]![0]!.GetValue<string>());

        // Empty list: no program opens the tab.
        Assert.True((await PcEditAsync(http, """{"type":"editor","v":1,"id":"pc-4","op":"section-change","source":"tabs.apps","change":{"action":"set","profileId":"work","apps":[]}}"""))["ok"]!.GetValue<bool>());
        Assert.Null(JsonNode.Parse(LayoutJson)!["profiles"]![0]!["autoSwitch"]);
    }

    [Theory]
    [InlineData("calculator", @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App")] // typed name
    [InlineData("Calculato", @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App")]  // the only name starting so
    [InlineData("notepad", @"shell:AppsFolder\Notepad")]                                           // exact beats "Notepad++"
    [InlineData("note", "note")]                                                                   // two match: left as typed
    [InlineData(@"C:\Tools\x.exe", @"C:\Tools\x.exe")]                                              // a path stays a path
    public async Task A_typed_program_name_opens_the_app_with_that_name(string typed, string launched)
    {
        using var deck = await ConnectAsync();
        using var http = PcEditor();
        var body = new JsonObject { ["type"] = "editor", ["v"] = 1, ["id"] = "pc-1", ["op"] = "add", ["profileId"] = "work", ["pageId"] = "p1",
            ["key"] = new JsonObject { ["label"] = "App", ["action"] = new JsonObject { ["do"] = "app.launch", ["path"] = typed } } };
        var add = await PcEditAsync(http, body.ToJsonString());
        var keyId = add["data"]!["keyId"]!.GetValue<string>();
        var layout = (LayoutMessage)(await deck.ReceiveUntilAsync(m => m is LayoutMessage))[^1];
        var page = layout.Profiles[0].Pages.First(p => p.Keys.Any(k => k.Id == keyId)).Id;
        await deck.SendAsync(new PressMessage { Id = "p-app", KeyId = keyId, ProfileId = "work", PageId = page, Kind = "tap", Ts = 1 });
        await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" or "error" });
        Assert.Equal(launched, Assert.Single(_processes.Launched).Path);
    }

    [Fact]
    public async Task A_web_address_without_https_still_opens()
    {
        using var deck = await ConnectAsync();
        using var http = PcEditor();
        var add = await PcEditAsync(http, """{"type":"editor","v":1,"id":"pc-1","op":"add","profileId":"work","pageId":"p1","key":{"label":"Twitch","action":{"do":"url.open","url":" twitch.tv/someone "}}}""");
        var keyId = add["data"]!["keyId"]!.GetValue<string>();
        var layout = (LayoutMessage)(await deck.ReceiveUntilAsync(m => m is LayoutMessage))[^1];
        var page = layout.Profiles[0].Pages.First(p => p.Keys.Any(k => k.Id == keyId)).Id;
        await deck.SendAsync(new PressMessage { Id = "p-url", KeyId = keyId, ProfileId = "work", PageId = page, Kind = "tap", Ts = 1 });
        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" or "error" });
        Assert.Equal("done", ((ActionStatusMessage)msgs[^1]).Status);
        Assert.Equal("https://twitch.tv/someone", _system.Urls.Single());
    }

    [Fact]
    public async Task Pc_undo_never_throws_away_a_change_made_on_a_phone()
    {
        using var deck = await ConnectAsync();
        using var http = PcEditor();
        var moved = await PcEditAsync(http, """{"type":"editor","v":1,"id":"pc-1","op":"move","profileId":"work","pageId":"p1","keyId":"lock","toKeyId":"mic"}""");
        Assert.True(moved["ok"]!.GetValue<bool>());
        Assert.True((await EditAsync(deck, Op("update") with { KeyId = "lock", Key = new EditKey(Label: "Bye") })).Ok);

        var undo = JsonNode.Parse(await (await http.PostAsync("/edit/api/undo?locale=en", null)).Content.ReadAsStringAsync())!;
        Assert.Equal("edit.changed-elsewhere", undo["error"]!["code"]!.GetValue<string>());
        Assert.Contains("\"Bye\"", LayoutJson); // the phone's change stays
        Assert.Equal(0, JsonNode.Parse(await http.GetStringAsync("/edit/api/state"))!["undo"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_short_name_shows_on_the_key_and_the_full_name_stays_in_the_form()
    {
        using var deck = await ConnectAsync();
        Assert.True((await EditAsync(deck, Op("update") with { KeyId = "lock", Key = new EditKey(Label: "Twitch: League of Legends", ShortLabel: " LoL ") })).Ok);
        var layout = (LayoutMessage)(await deck.ReceiveUntilAsync(m => m is LayoutMessage))[^1];
        Assert.Equal("LoL", layout.Profiles.SelectMany(p => p.Pages).SelectMany(p => p.Keys).Single(k => k.Id == "lock").Label);
        var detail = (await EditAsync(deck, Op("key") with { KeyId = "lock" })).Data!;
        Assert.Equal("Twitch: League of Legends", detail["label"]!.GetValue<string>());
        Assert.Equal("LoL", detail["shortLabel"]!.GetValue<string>());

        // Clearing it shows the full name again.
        Assert.True((await EditAsync(deck, Op("update") with { KeyId = "lock", Key = new EditKey(ShortLabel: "") })).Ok);
        layout = (LayoutMessage)(await deck.ReceiveUntilAsync(m => m is LayoutMessage))[^1];
        Assert.Equal("Twitch: League of Legends", layout.Profiles.SelectMany(p => p.Pages).SelectMany(p => p.Keys).Single(k => k.Id == "lock").Label);
        Assert.DoesNotContain("shortLabel", LayoutJson);
    }

    // ---------- M9: tabs, pages, folders ----------

    private JsonObject LayoutFile => JsonNode.Parse(LayoutJson)!.AsObject();
    private JsonObject ProfileJson(string id) => LayoutFile["profiles"]!.AsArray().OfType<JsonObject>().Single(p => p["id"]!.GetValue<string>() == id);

    [Fact]
    public async Task Tabs_and_pages_can_be_added_renamed_moved_and_deleted()
    {
        using var deck = await ConnectAsync();
        var add = await EditAsync(deck, Op("profile-add") with { Name = " Music ", Icon = "music_note" });
        Assert.True(add.Ok, add.Error?.Message);
        var tab = add.Data!["profileId"]!.GetValue<string>();
        Assert.Matches("^t-[0-9a-f]{6}$", tab);
        var layout = (LayoutMessage)(await deck.ReceiveUntilAsync(m => m is LayoutMessage))[^1];
        Assert.Equal(("Music", "music_note"), (layout.Profiles[^1].Name, layout.Profiles[^1].Icon));

        Assert.True((await EditAsync(deck, Op("profile-update") with { ProfileId = tab, Name = "Songs", Icon = "", Index = 0 })).Ok);
        var first = LayoutFile["profiles"]![0]!;
        Assert.Equal(("Songs", null), (first["name"]!.GetValue<string>(), first["icon"]));

        var page = await EditAsync(deck, Op("page-add") with { ProfileId = tab, Name = "Two" });
        Assert.Equal("p2", page.Data!["pageId"]!.GetValue<string>());
        // An empty new page is sent to decks too (so keys can be added there).
        await deck.ReceiveUntilAsync(m => m is LayoutMessage l && l.Profiles.Any(p => p.Id == tab && p.Pages.Any(pg => pg.Id == "p2" && pg.Keys.Count == 0)));
        Assert.True((await EditAsync(deck, Op("add") with { ProfileId = tab, PageId = "p2", Key = new EditKey("Only here", "star") })).Ok);
        Assert.True((await EditAsync(deck, Op("page-update") with { ProfileId = tab, PageId = "p2", Name = "", Index = 0 })).Ok);
        Assert.Equal("p2", ProfileJson(tab)["pages"]![0]!["id"]!.GetValue<string>());
        Assert.Null(ProfileJson(tab)["pages"]![0]!["name"]);

        Assert.True((await EditAsync(deck, Op("page-delete") with { ProfileId = tab, PageId = "p2" })).Ok);
        Assert.DoesNotContain("Only here", LayoutJson); // its key went with it
        Assert.Equal("edit.last-one", (await EditAsync(deck, Op("page-delete") with { ProfileId = tab, PageId = "p1" })).Error!.Code);
        Assert.True((await EditAsync(deck, Op("profile-delete") with { ProfileId = tab })).Ok);
        Assert.DoesNotContain(tab, LayoutJson);
        Assert.Equal("edit.invalid", (await EditAsync(deck, Op("profile-add") with { Name = "  " })).Error!.Code);
    }

    /// <summary>M27: a Twitch connection in a test (records the channel; the test feeds lines and says "joined").</summary>
    private sealed class FakeChatConnection : Kopche.Core.Chat.IChatConnection
    {
        public volatile string? Channel;
        public volatile Action<string>? Line;
        public volatile Action? Joined;

        public async Task RunAsync(string channel, Action<string> onLine, Action onJoined, CancellationToken ct)
        {
            (Channel, Line, Joined) = (channel, onLine, onJoined);
            try { await Task.Delay(Timeout.Infinite, ct); }
            finally { Channel = null; }
        }
    }

    [Fact]
    public async Task A_chat_tab_shows_the_twitch_channel_set_on_the_settings_page()
    {
        using var deck = await ConnectAsync();
        var add = await EditAsync(deck, Op("profile-add") with { Name = "", Kind = "chat" });
        Assert.True(add.Ok, add.Error?.Message);
        var tab = add.Data!["profileId"]!.GetValue<string>();
        // The layout has the chat tab, named in the deck's language (bg); then the chat status: no channel yet.
        var got = await deck.ReceiveUntilAsync(m => m is ChatMessage);
        var layout = (LayoutMessage)got.Last(m => m is LayoutMessage);
        Assert.Equal(("Чат", "chat", "chat"), (layout.Profiles[^1].Name, layout.Profiles[^1].Icon, layout.Profiles[^1].Kind));
        Assert.Equal("no-channel", ((ChatMessage)got[^1]).Status);
        Assert.Null(_chat.Channel); // no channel: no connection to Twitch

        // Only one chat tab; no keys or pages on it.
        Assert.Equal("edit.chat-exists", (await EditAsync(deck, Op("profile-add") with { Name = "", Kind = "chat" })).Error!.Code);
        Assert.Equal("edit.chat-tab", (await EditAsync(deck, Op("add") with { ProfileId = tab, PageId = "p1", Key = new EditKey("x", "star") })).Error!.Code);
        Assert.Equal("edit.chat-tab", (await EditAsync(deck, Op("page-add") with { ProfileId = tab })).Error!.Code);

        // The Settings page sets the channel: the PC connects, and the deck follows the status and the lines.
        var settings = _host.Services.GetRequiredService<Kopche.Core.Editor.SettingsPage>();
        await settings.SetTwitchAsync("https://www.twitch.tv/My_Channel", "en");
        Assert.Contains("my_channel", File.ReadAllText(Path.Combine(_configDir, "settings.json")));
        await WaitUntilAsync(() => _chat.Channel == "my_channel" && _chat.Joined != null, "connected to the channel");
        await deck.ReceiveUntilAsync(m => m is ChatMessage { Status: "connecting", Channel: "my_channel" });
        _chat.Joined!();
        await deck.ReceiveUntilAsync(m => m is ChatMessage { Status: "live" });
        _chat.Line!(Kopche.Core.Chat.TestLines.Message("Viewer", "Kappa hi", "#00FF00", "25:0-4", id: "m1"));
        var lines = (ChatMessage)(await deck.ReceiveUntilAsync(m => m is ChatMessage { Lines.Count: > 0 }))[^1];
        Assert.Equal([new ChatPart("Kappa", "25"), new ChatPart(" hi")], lines.Lines![0].Parts);
        _chat.Line!("@target-msg-id=m1 :tmi.twitch.tv CLEARMSG #my_channel :Kappa hi");
        Assert.Equal(["m1"], ((ChatMessage)(await deck.ReceiveUntilAsync(m => m is ChatMessage { Remove: not null }))[^1]).Remove!);

        // A deck that connects later gets the last lines at once.
        _chat.Line!(Kopche.Core.Chat.TestLines.Message("Ann", "hello", id: "m2"));
        await WaitUntilAsync(() => _host.Services.GetRequiredService<Kopche.Core.Chat.ChatHub>().Snapshot().Lines!.Count == 1, "the line kept");
        using var later = await ConnectAsync("deck2");
        var first = await later.ReceiveAsync<ChatMessage>();
        Assert.Equal(("live", true, "m2"), (first.Status, first.Replace, first.Lines!.Single().Id));

        // Deleting the tab stops reading the chat.
        Assert.True((await EditAsync(deck, Op("profile-delete") with { ProfileId = tab })).Ok);
        await WaitUntilAsync(() => _chat.Channel == null, "disconnected from Twitch");
    }

    [Fact]
    public async Task Folders_hold_keys_moved_in_and_go_away_with_their_key()
    {
        using var deck = await ConnectAsync();
        var add = await EditAsync(deck, Op("folder-add") with { ProfileId = "work", PageId = "p1", Name = "Tools" });
        Assert.True(add.Ok, add.Error?.Message);
        var (folder, folderKey) = (add.Data!["folderId"]!.GetValue<string>(), add.Data["keyId"]!.GetValue<string>());
        Assert.Equal(("Tools", "folder", folder), (LayoutFile["keys"]![folderKey]!["label"]!.GetValue<string>(), LayoutFile["keys"]![folderKey]!["icon"]!.GetValue<string>(), LayoutFile["keys"]![folderKey]!["folder"]!.GetValue<string>()));

        var mine = (await EditAsync(deck, Op("add") with { ProfileId = "work", PageId = "p1", Key = new EditKey("Mine", "star") })).Data!["keyId"]!.GetValue<string>();
        var moved = await EditAsync(deck, Op("move") with { ProfileId = "work", PageId = "p1", KeyId = mine, ToProfileId = "work", ToFolderId = folder });
        Assert.True(moved.Ok, moved.Error?.Message);
        var layout = (LayoutMessage)(await deck.ReceiveUntilAsync(m => m is LayoutMessage l && l.Profiles[0].Folders!.Any(f => f.Id == folder && f.Keys.Any(k => k.Id == mine))))[^1];
        Assert.DoesNotContain(layout.Profiles[0].Pages.SelectMany(p => p.Keys), k => k.Id == mine);

        Assert.True((await EditAsync(deck, Op("move") with { ProfileId = "work", PageId = "p1", KeyId = "lock", ToProfileId = "gaming", ToPageId = "p1" })).Ok);
        Assert.Contains("lock", ProfileJson("gaming")["pages"]![0]!["keys"]!.AsArray().Select(k => k!.ToString()));
        Assert.Equal("edit.cannot-move", (await EditAsync(deck, Op("move") with { ProfileId = "work", PageId = "p1", KeyId = folderKey, ToProfileId = "work", ToFolderId = folder })).Error!.Code);
        Assert.Equal("edit.cannot-move", (await EditAsync(deck, Op("move") with { ProfileId = "work", PageId = "p1", KeyId = folderKey, ToProfileId = "gaming", ToPageId = "p1" })).Error!.Code);

        Assert.True((await EditAsync(deck, Op("update") with { KeyId = folderKey, Key = new EditKey(Label: "Box") })).Ok);
        Assert.Equal("Box", ProfileJson("work")["folders"]!.AsArray().Single(f => f!["id"]!.GetValue<string>() == folder)!["name"]!.GetValue<string>());

        Assert.True((await EditAsync(deck, Op("delete") with { ProfileId = "work", PageId = "p1", KeyId = folderKey })).Ok);
        Assert.DoesNotContain(folder, LayoutJson);
        Assert.DoesNotContain(mine, LayoutJson); // it was only in that folder
    }

    [Fact]
    public async Task Paste_makes_an_independent_copy_and_a_folder_key_gets_its_own_folder()
    {
        using var deck = await ConnectAsync();
        var mine = (await EditAsync(deck, Op("add") with { ProfileId = "work", PageId = "p1", Key = new EditKey("Mine", "star", Color: "red") })).Data!["keyId"]!.GetValue<string>();
        var paste = await EditAsync(deck, Op("paste") with { KeyId = mine, ProfileId = "gaming", PageId = "p1" });
        Assert.True(paste.Ok, paste.Error?.Message);
        var copy = paste.Data!["keyId"]!.GetValue<string>();
        Assert.NotEqual(mine, copy);
        Assert.True(JsonNode.DeepEquals(LayoutFile["keys"]![mine], LayoutFile["keys"]![copy]));
        Assert.Contains(copy, ProfileJson("gaming")["pages"]![0]!["keys"]!.AsArray().Select(k => k!.ToString()));
        Assert.True((await EditAsync(deck, Op("update") with { KeyId = copy, Key = new EditKey(Label: "Other") })).Ok);
        Assert.Equal("Mine", LayoutFile["keys"]![mine]!["label"]!.GetValue<string>());

        // A folder with a key inside: the copy opens a new folder with a copy of that key.
        var add = await EditAsync(deck, Op("folder-add") with { ProfileId = "work", PageId = "p1", Name = "Tools" });
        var (folder, folderKey) = (add.Data!["folderId"]!.GetValue<string>(), add.Data["keyId"]!.GetValue<string>());
        Assert.True((await EditAsync(deck, Op("move") with { ProfileId = "work", PageId = "p1", KeyId = mine, ToProfileId = "work", ToFolderId = folder })).Ok);
        var folderCopy = (await EditAsync(deck, Op("paste") with { KeyId = folderKey, ProfileId = "gaming", PageId = "p1" })).Data!["keyId"]!.GetValue<string>();
        var newFolder = LayoutFile["keys"]![folderCopy]!["folder"]!.GetValue<string>();
        Assert.NotEqual(folder, newFolder);
        var inside = ProfileJson("gaming")["folders"]!.AsArray().Single(f => f!["id"]!.GetValue<string>() == newFolder)!["keys"]!.AsArray().Single()!.ToString();
        Assert.NotEqual(mine, inside);
        Assert.Equal("Mine", LayoutFile["keys"]![inside]!["label"]!.GetValue<string>());

        // Deleting the original folder leaves the copy whole.
        Assert.True((await EditAsync(deck, Op("delete") with { ProfileId = "work", PageId = "p1", KeyId = folderKey })).Ok);
        Assert.DoesNotContain(mine, LayoutJson);
        Assert.Contains(inside, LayoutJson);
        Assert.Equal("edit.not-found", (await EditAsync(deck, Op("paste") with { KeyId = "nope", ProfileId = "work", PageId = "p1" })).Error!.Code);
    }

    [Fact]
    public async Task Steps_of_a_ready_made_key_are_edited_in_a_form_and_it_becomes_the_key_s_own()
    {
        using var deck = await ConnectAsync();
        var detail = (await EditAsync(deck, Op("key") with { KeyId = "start_work" })).Data!;
        var steps = detail["steps"]!.AsArray();
        Assert.Equal(5, steps.Count);
        Assert.Equal("wait", steps[1]!["do"]!.GetValue<string>());
        Assert.Null((await EditAsync(deck, Op("key") with { KeyId = "mic" })).Data!["steps"]); // on/off: not a plain list

        // Drop the first two steps, put a longer wait between the rest, keep the step names.
        var mine = new JsonArray(steps[2]!.DeepClone(), new JsonObject { ["do"] = "wait", ["ms"] = 1500 }, steps[4]!.DeepClone());
        var r = await EditAsync(deck, Op("update") with { KeyId = "start_work", Key = new EditKey(Steps: mine) });
        Assert.True(r.Ok, r.Error?.Message);
        var def = LayoutFile["keys"]!["start_work"]!.AsObject();
        Assert.Null(def["template"]);
        Assert.Equal("rocket_launch", def["icon"]!.GetValue<string>());
        Assert.Equal("Start work", def["label"]!["en"]!.GetValue<string>());
        Assert.Equal(["app.launch", "wait", "url.open"], def["actions"]!.AsArray().Select(s => s!["do"]!.GetValue<string>()));
        Assert.Equal("Outlook", def["actions"]![0]!["name"]!.GetValue<string>());
        Assert.Equal(1500, def["actions"]![1]!["ms"]!.GetValue<long>());

        // A made-up flow step is refused; one action left = an ordinary key again.
        var bad = new JsonArray(new JsonObject { ["do"] = "remember", ["name"] = "x", ["value"] = "1" });
        Assert.Equal("edit.read-only", (await EditAsync(deck, Op("update") with { KeyId = "start_work", Key = new EditKey(Steps: bad) })).Error!.Code);
        Assert.Equal("params.invalid", (await EditAsync(deck, Op("update") with { KeyId = "start_work", Key = new EditKey(Steps: new JsonArray(new JsonObject { ["do"] = "wait", ["ms"] = -5 })) })).Error!.Code);
        Assert.True((await EditAsync(deck, Op("update") with { KeyId = "start_work", Key = new EditKey(Steps: new JsonArray(new JsonObject { ["do"] = "url.open", ["url"] = "https://example.org" })) })).Ok);
        Assert.Equal("simple", (await EditAsync(deck, Op("key") with { KeyId = "start_work" })).Data!["kind"]!.GetValue<string>());
    }

    [Fact]
    public async Task Clear_action_makes_a_label_only_key()
    {
        using var deck = await ConnectAsync();
        var r = await EditAsync(deck, Op("update") with { KeyId = "mic", Key = new EditKey(ClearAction: true) });
        Assert.True(r.Ok, r.Error?.Message);
        var def = LayoutFile["keys"]!["mic"]!.AsObject();
        Assert.Null(def["template"]);
        Assert.Null(def["on"]);
        Assert.Null(def["state"]);
        Assert.Equal("mic", def["icon"]!.GetValue<string>());
        var detail = (await EditAsync(deck, Op("key") with { KeyId = "mic" })).Data!;
        Assert.Equal("simple", detail["kind"]!.GetValue<string>());
        Assert.Null(detail["action"]);
        Assert.Empty(detail["steps"]!.AsArray());
        // The deck still gets it as a key with no action (pressing does nothing).
        var layout = (LayoutMessage)(await deck.ReceiveUntilAsync(m => m is LayoutMessage))[^1];
        Assert.Contains(layout.Profiles.SelectMany(p => p.Pages).SelectMany(p => p.Keys), k => k.Id == "mic");
    }

    // ---------- M7: editor ----------

    private static int _editId;

    private static async Task<EditorResultMessage> EditAsync(TestDeck deck, EditorMessage m)
    {
        var id = $"e-{Interlocked.Increment(ref _editId)}";
        await deck.SendAsync(m with { Id = id });
        return (EditorResultMessage)(await deck.ReceiveUntilAsync(x => x is EditorResultMessage r && r.Id == id))[^1];
    }

    private static EditorMessage Op(string op) => new("x", op);

    /// <summary>The layout file as it is now. Kopche may be writing it at this very moment: then try again shortly.</summary>
    private string LayoutJson
    {
        get
        {
            for (var i = 0; ; i++)
            {
                try { return File.ReadAllText(Path.Combine(_configDir, "layouts", "default.json")); }
                catch (IOException) when (i < 20) { Thread.Sleep(25); }
            }
        }
    }

    [Fact]
    public void Every_action_has_a_manifest_that_follows_the_schema()
    {
        var editor = _host.Server.Editor!;
        var registered = _host.Services.GetRequiredService<Kopche.Core.Actions.PluginRegistry>().All.Select(p => p.Info.Id).ToHashSet();
        var withManifest = editor.Catalog.All.Select(m => m["id"]!.GetValue<string>()).ToHashSet();
        Assert.Empty(registered.Except(withManifest));
        Assert.Empty(withManifest.Except(registered));
        foreach (var m in editor.Catalog.All)
        {
            var problem = Schemas.Validate(m.ToJsonString(), "config/plugin-manifest.schema.json");
            Assert.True(problem == null, $"{m["id"]}: {problem}");
            foreach (var lang in new[] { "bg", "ru" })
            {
                Assert.False(string.IsNullOrEmpty(m["name"]?[lang]?.GetValue<string>()), $"{m["id"]} has no {lang} name");
                if (m["description"] is JsonObject d) // descriptions are optional, but a translated one is translated fully
                    Assert.False(string.IsNullOrEmpty(d[lang]?.GetValue<string>()), $"{m["id"]} has no {lang} description");
            }
            foreach (var (name, p) in m["params"]!["properties"]!.AsObject())
                foreach (var lang in new[] { "bg", "ru" })
                    Assert.False(string.IsNullOrEmpty(p?["title"]?[lang]?.GetValue<string>()), $"{m["id"]}.{name} has no {lang} title");
        }
    }

    [Fact]
    public async Task Catalog_and_choices_come_in_the_deck_language()
    {
        _audio.StartApp("spotify.exe");
        using var deck = await ConnectAsync(); // locale bg
        var cat = await EditAsync(deck, Op("catalog"));
        Assert.True(cat.Ok);
        var mute = cat.Data!["actions"]!.AsArray().First(a => a!["id"]!.GetValue<string>() == "audio.mute")!;
        Assert.Equal("Заглушете микрофон или говорители", mute["name"]!.GetValue<string>());
        Assert.Equal("audio.devices", mute["params"]![0]!["optionsFrom"]!.GetValue<string>());
        Assert.Equal("Превключете", mute["params"]![1]!["choices"]![0]!["label"]!.GetValue<string>());
        var run = cat.Data["actions"]!.AsArray().First(a => a!["id"]!.GetValue<string>() == "run")!;
        Assert.False(run["enabled"]!.GetValue<bool>()); // risky: off until settings.json says so

        var devices = await EditAsync(deck, Op("options") with { Source = "audio.devices" });
        Assert.Equal(["mic", "speakers"], devices.Data!["options"]!.AsArray().Take(2).Select(o => o!["value"]!.GetValue<string>()));
        var apps = await EditAsync(deck, Op("options") with { Source = "audio.apps" });
        Assert.Contains(apps.Data!["options"]!.AsArray(), o => o!["value"]!.GetValue<string>() == "spotify.exe");
        var scenes = await EditAsync(deck, Op("options") with { Source = "obs.scenes" });
        Assert.NotEmpty(scenes.Data!["options"]!.AsArray());
        var unknown = await EditAsync(deck, Op("options") with { Source = "nope.list" });
        Assert.Equal("edit.not-found", unknown.Error!.Code);

        // Twitch categories are searched as you type (search: true); a list without search ignores the text.
        var twitch = cat.Data["actions"]!.AsArray().First(a => a!["id"]!.GetValue<string>() == "twitch.stream")!;
        var category = twitch["params"]!.AsArray().First(p => p!["name"]!.GetValue<string>() == "category")!;
        Assert.Equal("twitch.categories", category["optionsFrom"]!.GetValue<string>());
        Assert.True(category["search"]!.GetValue<bool>());
        Assert.Null(mute["params"]![0]!["search"]);
        var typed = await EditAsync(deck, Op("options") with { Source = "audio.devices", Query = "zzz" });
        Assert.Equal(devices.Data["options"]!.AsArray().Count, typed.Data!["options"]!.AsArray().Count);
        Assert.True((await EditAsync(deck, Op("options") with { Source = "twitch.categories", Query = "fort" })).Ok); // not logged in: an empty list
    }

    [Fact]
    public async Task A_key_made_on_the_phone_appears_on_every_deck_and_works()
    {
        using var deck = await ConnectAsync();
        using var other = await ConnectAsync("deck2");
        var add = await EditAsync(deck, Op("add") with
        {
            ProfileId = "work", PageId = "p1",
            Key = new EditKey("Speakers", "volume_off", OnColor: "purple", Action: new JsonObject { ["do"] = "audio.mute", ["device"] = "speakers" }),
        });
        Assert.True(add.Ok, add.Error?.Message);
        var keyId = add.Data!["keyId"]!.GetValue<string>();
        Assert.Matches("^k-[0-9a-f]{6}$", keyId);

        var layout = (LayoutMessage)(await deck.ReceiveUntilAsync(m => m is LayoutMessage))[^1];
        var key = layout.Profiles[0].Pages.SelectMany(p => p.Keys).Single(k => k.Id == keyId);
        Assert.Equal(("Speakers", "volume_off", "purple"), (key.Label, key.Icon, key.Looks!["on"].Color));
        Assert.Contains((await other.ReceiveUntilAsync(m => m is LayoutMessage)).OfType<LayoutMessage>().Single().Profiles[0].Pages.SelectMany(p => p.Keys), k => k.Id == keyId);
        Assert.Contains("\"state\": \"audio.device.muted('speakers')\"", LayoutJson);

        await deck.ReceiveUntilAsync(m => m is StateSnapshotMessage);
        await deck.SendAsync(new PressMessage { Id = "p-ed1", KeyId = keyId, ProfileId = "work", PageId = layout.Profiles[0].Pages.First(p => p.Keys.Any(k => k.Id == keyId)).Id, Kind = "tap", Ts = 1 });
        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" or "error" });
        Assert.Equal("done", ((ActionStatusMessage)msgs[^1]).Status);
        Assert.True(_audio.GetEndpoint("speakers")!.Muted);
        Assert.Contains(msgs.OfType<StateUpdateMessage>(), u => u.Keys?.GetValueOrDefault(keyId)?.Look == "on"); // truth: from Windows
        Assert.True(File.Exists(Path.Combine(_configDir, "layouts", "default.json.bak")));
    }

    [Fact]
    public async Task A_clock_tile_made_in_the_editor_shows_the_time_as_its_value()
    {
        using var deck = await ConnectAsync();
        var add = await EditAsync(deck, Op("add") with
        {
            ProfileId = "gaming", PageId = "p1",
            Key = new EditKey("Time", "schedule", Action: new JsonObject { ["do"] = "tile.clock" }),
        });
        Assert.True(add.Ok, add.Error?.Message);
        var keyId = add.Data!["keyId"]!.GetValue<string>();
        Assert.Equal("clock.time", LayoutFile["keys"]![keyId]!["dynamic"]!["value"]!.GetValue<string>());
        static string? ValueIn(Message m, string id) => m switch
        {
            StateUpdateMessage u => u.Keys?.GetValueOrDefault(id)?.Value,
            StateSnapshotMessage s => s.Keys.GetValueOrDefault(id)?.Value,
            _ => null,
        };
        var msgs = await deck.ReceiveUntilAsync(m => ValueIn(m, keyId) != null);
        Assert.Matches(@"^\d\d:\d\d$", ValueIn(msgs[^1], keyId));
        Assert.Equal("simple", (await EditAsync(deck, Op("key") with { KeyId = keyId })).Data!["kind"]!.GetValue<string>());

        // Another action takes the tile value away again.
        Assert.True((await EditAsync(deck, Op("update") with { KeyId = keyId, Key = new EditKey(Action: new JsonObject { ["do"] = "tile.clock", ["show"] = "date" }) })).Ok);
        Assert.Equal("clock.date", LayoutFile["keys"]![keyId]!["dynamic"]!["value"]!.GetValue<string>());
        Assert.True((await EditAsync(deck, Op("update") with { KeyId = keyId, Key = new EditKey(Action: new JsonObject { ["do"] = "media.next" }) })).Ok);
        Assert.Null(LayoutFile["keys"]![keyId]!["dynamic"]);
    }

    [Fact]
    public async Task A_battery_tile_shows_another_phones_battery_red_when_low_grey_when_gone()
    {
        using var deck = await ConnectAsync();
        var tablet = await ConnectAsync("tablet");
        var add = await EditAsync(deck, Op("add") with
        {
            ProfileId = "gaming", PageId = "p1",
            Key = new EditKey("Tablet", "battery_full", Action: new JsonObject { ["do"] = "tile.battery", ["phone"] = tablet.DeviceId }),
        });
        Assert.True(add.Ok, add.Error?.Message);
        var keyId = add.Data!["keyId"]!.GetValue<string>();
        Assert.Equal($"phone.show('{tablet.DeviceId}')", LayoutFile["keys"]![keyId]!["dynamic"]!["value"]!.GetValue<string>());
        KeyState? In(Message m) => m switch
        {
            StateUpdateMessage u => u.Keys?.GetValueOrDefault(keyId),
            StateSnapshotMessage s => s.Keys.GetValueOrDefault(keyId),
            _ => null,
        };
        // The tablet has not said anything yet: grey.
        var msgs = await deck.ReceiveUntilAsync(m => In(m) != null);
        Assert.Equal("unavailable", In(msgs[^1])!.Look);

        await tablet.SendAsync(new DeviceStatusMessage(15, false));
        msgs = await deck.ReceiveUntilAsync(m => In(m)?.Value == "15%");
        Assert.Equal("on", In(msgs[^1])!.Look); // low and not charging → red

        await tablet.SendAsync(new DeviceStatusMessage(16, true));
        msgs = await deck.ReceiveUntilAsync(m => In(m)?.Value == "16%");
        Assert.Equal("off", In(msgs[^1])!.Look); // charging → normal

        tablet.Dispose(); // the tablet goes away: the tile can't know any more
        msgs = await deck.ReceiveUntilAsync(m => In(m)?.Look == "unavailable");
        Assert.Null(In(msgs[^1])!.Value);
    }

    [Fact]
    public async Task A_timer_tile_starts_on_tap_turns_red_at_zero_and_resets_on_hold()
    {
        using var deck = await ConnectAsync();
        var add = await EditAsync(deck, Op("add") with
        {
            ProfileId = "gaming", PageId = "p1",
            Key = new EditKey("Tea", "timer", Action: new JsonObject { ["do"] = "timer.toggle", ["minutes"] = 0, ["seconds"] = 1, ["name"] = "tea" }),
        });
        Assert.True(add.Ok, add.Error?.Message);
        var keyId = add.Data!["keyId"]!.GetValue<string>();
        var def = LayoutFile["keys"]![keyId]!;
        Assert.Equal("timer.left('tea|0|1')", def["dynamic"]!["value"]!.GetValue<string>());
        Assert.Equal("reset", def["longPress"]![0]!["mode"]!.GetValue<string>());
        Assert.Equal("red", def["looks"]!["on"]!["color"]!.GetValue<string>());
        Assert.Equal("simple", (await EditAsync(deck, Op("key") with { KeyId = keyId })).Data!["kind"]!.GetValue<string>());
        var layout = (LayoutMessage)(await deck.ReceiveUntilAsync(m => m is LayoutMessage))[^1];
        Assert.True(layout.Profiles.Single(p => p.Id == "gaming").Pages.SelectMany(p => p.Keys).Single(k => k.Id == keyId).HasLongPress);

        await deck.SendAsync(new PressMessage { Id = "p-t1", KeyId = keyId, ProfileId = "gaming", PageId = "p1", Kind = "tap", Ts = 1 });
        static KeyState? In(Message m, string id) => m switch
        {
            StateUpdateMessage u => u.Keys?.GetValueOrDefault(id),
            StateSnapshotMessage s => s.Keys.GetValueOrDefault(id),
            _ => null,
        };
        var done = await deck.ReceiveUntilAsync(m => In(m, keyId) is { Look: "on" });
        Assert.Equal("0:00", In(done[^1], keyId)!.Value);

        await deck.SendAsync(new PressMessage { Id = "p-t2", KeyId = keyId, ProfileId = "gaming", PageId = "p1", Kind = "long", Ts = 2 });
        var reset = await deck.ReceiveUntilAsync(m => In(m, keyId) is { Look: "off" });
        Assert.Equal("0:01", In(reset[^1], keyId)!.Value);
    }

    [Fact]
    public async Task Game_push_to_talk_key_is_amber_while_waiting_and_green_while_the_game_is_in_front()
    {
        using var deck = await ConnectAsync();
        var add = await EditAsync(deck, Op("add") with
        {
            ProfileId = "gaming", PageId = "p1",
            Key = new EditKey("Party", "mic", Action: new JsonObject { ["do"] = "game.ptt" }),
        });
        Assert.True(add.Ok, add.Error?.Message);
        var keyId = add.Data!["keyId"]!.GetValue<string>();
        var def = LayoutFile["keys"]![keyId]!;
        Assert.Equal("game.ptt('games|Pause')", def["state"]!.GetValue<string>());
        Assert.Equal("game.ptt.look('games|Pause')", def["dynamic"]!["look"]!.GetValue<string>());
        Assert.Equal("game.ptt.badge('games|Pause')", def["dynamic"]!["badge"]!.GetValue<string>());
        Assert.Equal(("green", "amber"), (def["looks"]!["on"]!["color"]!.GetValue<string>(), def["looks"]!["paused"]!["color"]!.GetValue<string>()));
        var layout = (LayoutMessage)(await deck.ReceiveUntilAsync(m => m is LayoutMessage))[^1];
        Assert.Equal("amber", layout.Profiles.Single(p => p.Id == "gaming").Pages.SelectMany(p => p.Keys).Single(k => k.Id == keyId).Looks!["paused"].Color);

        static KeyState? In(Message m, string id) => m switch
        {
            StateUpdateMessage u => u.Keys?.GetValueOrDefault(id),
            StateSnapshotMessage s => s.Keys.GetValueOrDefault(id),
            _ => null,
        };
        _foreground.Set("chrome.exe");
        await deck.SendAsync(new PressMessage { Id = "p-g1", KeyId = keyId, ProfileId = "gaming", PageId = "p1", Kind = "tap", Ts = 1 });
        var waiting = await deck.ReceiveUntilAsync(m => In(m, keyId) is { Look: "paused" });
        Assert.Equal("⏸", In(waiting[^1], keyId)!.Badge);
        Assert.Empty(_held.Held); // the browser in front never gets the key

        _foreground.Set("FortniteClient-Win64-Shipping.exe"); // in the "games" group of the example config
        var talking = await deck.ReceiveUntilAsync(m => In(m, keyId) is { Look: "on" });
        Assert.Null(In(talking[^1], keyId)!.Badge);
        Assert.Equal(["pause"], _held.Held);

        await deck.SendAsync(new PressMessage { Id = "p-g2", KeyId = keyId, ProfileId = "gaming", PageId = "p1", Kind = "tap", Ts = 2 });
        await deck.ReceiveUntilAsync(m => In(m, keyId) is { Look: "off" });
        Assert.Empty(_held.Held);
    }

    [Fact]
    public void Clock_reads_the_time_date_and_12_hour_time()
    {
        var clock = new Kopche.Plugins.Builtin.ClockStateProvider(() => new DateTime(2026, 12, 4, 14, 5, 9), startTimer: false);
        Assert.Equal("14:05", clock.Read(new Kopche.Core.State.StateRef("clock.time")));
        Assert.Equal("2:05 PM", clock.Read(new Kopche.Core.State.StateRef("clock.time12")));
        Assert.Equal("04.12", clock.Read(new Kopche.Core.State.StateRef("clock.date")));
        Assert.NotNull(clock.Check(new Kopche.Core.State.StateRef("clock.seconds")));
        var fired = 0;
        clock.Changed += () => fired++;
        clock.Tick();
        Assert.Equal(1, fired);
    }

    [Fact]
    public async Task Editing_a_template_key_keeps_its_recipe_and_other_language()
    {
        using var deck = await ConnectAsync();
        var detail = await EditAsync(deck, Op("key") with { KeyId = "mic" });
        Assert.Equal("template", detail.Data!["kind"]!.GetValue<string>());
        Assert.Null(detail.Data["action"]);

        var same = await EditAsync(deck, Op("update") with { KeyId = "mic", Key = new EditKey(Label: detail.Data["label"]!.GetValue<string>(), Color: "blue") });
        Assert.True(same.Ok);
        var json = JsonNode.Parse(LayoutJson)!;
        Assert.Equal("mic-toggle", json["keys"]!["mic"]!["template"]!.GetValue<string>());
        Assert.Null(json["keys"]!["mic"]!["label"]); // unchanged label: still from the template, both languages
        Assert.Equal("blue", json["keys"]!["mic"]!["looks"]!["off"]!["color"]!.GetValue<string>());
        Assert.NotNull(json["keys"]!["mic"]!["looks"]!["on"]); // the template's "on" look is kept

        var action = await EditAsync(deck, Op("update") with { KeyId = "mic", Key = new EditKey(Action: new JsonObject { ["do"] = "media.next" }) });
        Assert.Equal("edit.read-only", action.Error!.Code);
    }

    [Fact]
    public async Task Keys_move_by_swapping_and_delete_removes_unused_definitions()
    {
        using var deck = await ConnectAsync();
        var moved = await EditAsync(deck, Op("move") with { ProfileId = "work", PageId = "p1", KeyId = "lock", ToKeyId = "mic" });
        Assert.True(moved.Ok);
        var page = JsonNode.Parse(LayoutJson)!["profiles"]![0]!["pages"]![0]!["keys"]!.AsArray().Select(k => k!.ToString()).ToList();
        Assert.Equal(("lock", "mic"), (page[0], page[8]));
        Assert.True((await EditAsync(deck, Op("move") with { ProfileId = "work", PageId = "p1", KeyId = "lock" })).Ok); // empty cell = the end
        Assert.Equal("lock", JsonNode.Parse(LayoutJson)!["profiles"]![0]!["pages"]![0]!["keys"]!.AsArray()[^1]!.ToString());

        Assert.True((await EditAsync(deck, Op("delete") with { ProfileId = "work", PageId = "p1", KeyId = "lock" })).Ok);
        Assert.Null(JsonNode.Parse(LayoutJson)!["keys"]!["lock"]);
        Assert.True((await EditAsync(deck, Op("delete") with { ProfileId = "work", PageId = "p1", KeyId = "mic" })).Ok);
        Assert.NotNull(JsonNode.Parse(LayoutJson)!["keys"]!["mic"]); // still on the Gaming and Stream tabs
        var missing = await EditAsync(deck, Op("add") with { ProfileId = "work", PageId = "p1", Key = new EditKey(Action: new JsonObject { ["do"] = "url.open" }) });
        Assert.Equal("params.invalid", missing.Error!.Code);
    }

    [Fact]
    public async Task A_picture_from_the_phone_becomes_a_key_icon_served_only_to_paired_decks()
    {
        using var deck = await ConnectAsync();
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
        var up = await EditAsync(deck, Op("image") with { Data = Convert.ToBase64String(png) });
        var icon = up.Data!["icon"]!.GetValue<string>();
        Assert.Matches("^img:[0-9a-f]{64}$", icon);
        Assert.True((await EditAsync(deck, Op("update") with { KeyId = "next", Key = new EditKey(Icon: icon) })).Ok);
        var layout = (LayoutMessage)(await deck.ReceiveUntilAsync(m => m is LayoutMessage))[^1];
        Assert.Equal(icon, layout.Profiles[0].Pages.SelectMany(p => p.Keys).Single(k => k.Id == "next").Icon);

        using var http = new HttpClient();
        var url = $"http://127.0.0.1:{_host.Port}/img/{icon[4..]}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(url)).StatusCode);
        var (id, token) = _creds["deck1"];
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("Authorization", $"Kopche {id} {token}");
        var res = await http.SendAsync(req);
        Assert.Equal(png, await res.Content.ReadAsByteArrayAsync());
        Assert.Equal("edit.invalid", (await EditAsync(deck, Op("image") with { Data = Convert.ToBase64String([1, 2, 3]) })).Error!.Code);
    }

    // ---------- M5: run, http, keys, text, clipboard, power ----------

    /// <summary>One-key layout for action tests: key "k" runs <paramref name="steps"/> (JSON array).</summary>
    private void OneKey(string steps, string longPress = "[]")
    {
        var layout = JsonNode.Parse($$"""
        { "name": "t", "profiles": [{ "id": "a", "name": "A", "pages": [{ "id": "p1", "keys": ["k"] }] }],
          "keys": { "k": { "label": "K", "actions": {{steps}}, "longPress": {{longPress}} } } }
        """)!.AsObject();
        _host.Server.ReplaceLayout(LayoutConfig.FromJson(layout, new Dictionary<string, JsonObject>()));
    }

    private static PressMessage KeyPress(string id, string kind = "tap") => new() { Id = id, KeyId = "k", ProfileId = "a", PageId = "p1", Kind = kind, Ts = 1 };

    private static async Task<ActionStatusMessage> FinalAsync(TestDeck deck) =>
        (ActionStatusMessage)(await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" or "error" or "cancelled" }))[^1];

    [Fact]
    public async Task Risky_actions_are_off_until_settings_turn_them_on()
    {
        OneKey("""[{ "do": "run", "command": "echo hi" }]""");
        using var deck = await ConnectAsync();
        await deck.SendAsync(KeyPress("r-1"));
        Assert.Equal("plugin.disabled", (await FinalAsync(deck)).Error!.Code);
        Assert.Empty(_system.Runs);

        Opts.PluginsEnabled["run"] = true;
        _system.RunExitCode = 3;
        OneKey("""[{ "do": "run", "command": "echo hi", "shell": "powershell", "wait": true }]""");
        await deck.ReceiveUntilAsync(m => m is StateSnapshotMessage); // layout reload
        await deck.SendAsync(KeyPress("r-2"));
        var st = await FinalAsync(deck);
        Assert.Equal(("run.failed", "powershell:echo hi"), (st.Error!.Code, _system.Runs.Single()));
    }

    [Fact]
    public async Task A_key_with_a_turned_off_step_runs_nothing_at_all()
    {
        // M19: the first step is harmless, but the key also presses keys (off): nothing runs, the key is grey.
        OneKey("""[{ "do": "audio.mute", "device": "mic", "mute": "toggle" }, { "do": "if", "cond": "true", "then": [{ "do": "keys.send", "keys": "a" }] }]""");
        using var deck = await ConnectAsync();
        Assert.Equal("unavailable", _host.Server.State.Get("k")!.Look);
        var calls = _audio.SetMuteCalls;
        await deck.SendAsync(KeyPress("t-1"));
        Assert.Equal("plugin.disabled", (await FinalAsync(deck)).Error!.Code);
        Assert.Equal(calls, _audio.SetMuteCalls);
        Assert.Empty(_input.Sent);
    }

    // ---------- M17: Settings page (risky actions, language, Restart Kopche) ----------

    private static async Task<JsonNode> SettingsAsync(HttpClient http, string? body = null, string locale = "en")
    {
        var r = body == null
            ? await http.GetAsync($"/edit/api/settings?locale={locale}")
            : await http.PostAsync($"/edit/api/settings?locale={locale}", new StringContent(body, Encoding.UTF8, "application/json"));
        r.EnsureSuccessStatusCode();
        return JsonNode.Parse(await r.Content.ReadAsStringAsync())!;
    }

    private static JsonNode Risky(JsonNode state, string id) => state["risky"]!.AsArray().Single(a => a!["id"]!.GetValue<string>() == id)!;

    private static bool CatalogSays(EditorResultMessage cat, string id) =>
        cat.Data!["actions"]!.AsArray().Single(a => a!["id"]!.GetValue<string>() == id)!["enabled"]!.GetValue<bool>();

    [Fact]
    public async Task Settings_page_turns_a_risky_action_on_at_once_and_phones_follow()
    {
        var file = Path.Combine(_configDir, "settings.json");
        var before = File.ReadAllText(file);
        OneKey("""[{ "do": "keys.send", "keys": "win+d" }]""");
        using var deck = await ConnectAsync(); // a Bulgarian phone
        deck.KeepAlive();
        using var http = PcEditor();
        using var stranger = PcEditor(withSecret: false);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/edit/api/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsync("/edit/api/settings", new StringContent("""{"risky":{"id":"run","on":true}}"""))).StatusCode);

        var st = await SettingsAsync(http, locale: "bg");
        Assert.Equal(["system.sleep", "system.shutdown", "system.restart", "run", "keys.send", "text.type"],
            st["risky"]!.AsArray().Select(a => a!["id"]!.GetValue<string>()));
        Assert.False(Risky(st, "keys.send")["on"]!.GetValue<bool>());
        Assert.Equal("Натиснете клавиши", Risky(st, "keys.send")["name"]!.GetValue<string>());
        Assert.Contains("прозореца отпред", Risky(st, "keys.send")["warning"]!.GetValue<string>());
        Assert.False(CatalogSays(await EditAsync(deck, Op("catalog")), "keys.send"));
        // M19: the key is grey with the "turned off" mark, and a tap says so in the phone's language.
        Assert.Equal(("unavailable", "⊘"), (_host.Server.State.Get("k")!.Look, _host.Server.State.Get("k")!.Badge));
        await deck.SendAsync(KeyPress("k-1"));
        var refusedTap = (await FinalAsync(deck)).Error!;
        Assert.Equal(("plugin.disabled", "Изключено в настройките на компютъра"), (refusedTap.Code, refusedTap.Message));

        // On: at once, no restart; the phone is told and its action list follows.
        var on = await SettingsAsync(http, """{"risky":{"id":"keys.send","on":true}}""", "bg");
        Assert.True(on["ok"]!.GetValue<bool>());
        Assert.True(Risky(on, "keys.send")["on"]!.GetValue<bool>());
        var notice = (NoticeMessage)(await deck.ReceiveUntilAsync(m => m is NoticeMessage))[^1];
        Assert.Equal(("actions-changed", "Включено на компютъра: Натиснете клавиши"), (notice.Code, notice.Text));
        Assert.True(CatalogSays(await EditAsync(deck, Op("catalog")), "keys.send"));
        Assert.Equal(("off", null), (_host.Server.State.Get("k")!.Look, _host.Server.State.Get("k")!.Badge)); // normal at once
        await deck.SendAsync(KeyPress("k-2"));
        Assert.Equal("done", (await FinalAsync(deck)).Status);
        Assert.Equal(["keys:win+d"], _input.Sent);
        // Only that one value changed in the file: order, other fields and spacing are as they were.
        Assert.Equal(before.Replace("\"keys.send\": false", "\"keys.send\": true"), File.ReadAllText(file));

        // Off: no question, back to grey.
        var off = await SettingsAsync(http, """{"risky":{"id":"keys.send","on":false}}""", "bg");
        Assert.False(Risky(off, "keys.send")["on"]!.GetValue<bool>());
        notice = (NoticeMessage)(await deck.ReceiveUntilAsync(m => m is NoticeMessage))[^1];
        Assert.Equal("Изключено на компютъра: Натиснете клавиши", notice.Text);
        Assert.Equal("⊘", _host.Server.State.Get("k")!.Badge);
        await deck.SendAsync(KeyPress("k-3"));
        Assert.Equal("plugin.disabled", (await FinalAsync(deck)).Error!.Code);
        Assert.Equal(before, File.ReadAllText(file));

        // Only risky actions can be switched here.
        var refused = await SettingsAsync(http, """{"risky":{"id":"audio.mute","on":false}}""");
        Assert.Equal((false, "settings.unknown"), (refused["ok"]!.GetValue<bool>(), refused["code"]!.GetValue<string>()));

    }

    // ---------- M21: Import → "Add to mine" ----------

    [Fact]
    public async Task Import_add_to_mine_adds_the_ticked_tab_after_a_restore_point_and_can_be_undone()
    {
        var backups = _host.Services.GetRequiredService<Kopche.Core.Backup.BackupService>();
        var zip = backups.Export(includePoints: false); // this PC's own keys: every tab name is taken
        var before = LayoutJson;
        using var http = PcEditor();
        var opened = JsonNode.Parse(await (await http.PostAsync("/edit/api/backups/open?locale=en", new ByteArrayContent(zip))).Content.ReadAsStringAsync())!;
        Assert.True(opened["ok"]!.GetValue<bool>());
        var tab = opened["tabs"]![0]!;
        var tabId = tab["id"]!.GetValue<string>();
        var firstKey = tab["keys"]![0]!["id"]!.GetValue<string>();
        var token = opened["token"]!.GetValue<string>();
        Assert.Equal(tabId, JsonNode.Parse(await http.GetStringAsync($"/edit/api/backups/pending?token={token}&locale=en"))!["tabs"]![0]!["id"]!.GetValue<string>());

        var body = new JsonObject { ["tabs"] = new JsonObject { [tabId] = new JsonArray(firstKey) } };
        var merged = JsonNode.Parse(await (await http.PostAsync($"/edit/api/backups/merge?token={token}&locale=en", new StringContent(body.ToJsonString()))).Content.ReadAsStringAsync())!;
        Assert.True(merged["ok"]!.GetValue<bool>(), merged.ToJsonString());
        Assert.Equal(1, merged["keys"]!.GetValue<int>());
        Assert.EndsWith(" (2)", merged["tabs"]![0]!.GetValue<string>());
        await WaitUntilAsync(() => _host.Server.Layout.Profiles.Count == JsonNode.Parse(before)!["profiles"]!.AsArray().Count + 1, "the added tab in the running layout");
        // The token is used up; the restore point before it undoes it.
        Assert.False(JsonNode.Parse(await (await http.PostAsync($"/edit/api/backups/merge?token={token}", new StringContent(body.ToJsonString()))).Content.ReadAsStringAsync())!["ok"]!.GetValue<bool>());
        await backups.RestoreAsync(merged["undo"]!.GetValue<string>());
        Assert.Equal(JsonNode.Parse(before)!["profiles"]!.ToJsonString(), JsonNode.Parse(LayoutJson)!["profiles"]!.ToJsonString());
    }

    // ---------- M20: OBS connection, Start with Windows, deck port on the Settings page ----------

    [Fact]
    public async Task Settings_page_changes_the_OBS_connection_at_once_and_never_shows_the_password()
    {
        var file = Path.Combine(_configDir, "settings.json");
        using var http = PcEditor();
        var st = await SettingsAsync(http);
        Assert.Equal((true, "127.0.0.1", _obs.Port, "connected"), (st["obs"]!["enabled"]!.GetValue<bool>(), st["obs"]!["host"]!.GetValue<string>(),
            st["obs"]!["port"]!.GetValue<int>(), st["obs"]!["status"]!.GetValue<string>()));
        Assert.Null(st["startWithWindows"]); // a test copy doesn't manage it

        // Wrong port: Kopche lets go of OBS at once and keeps trying the new one.
        var wrong = FreePort();
        st = await SettingsAsync(http, $$$"""{"obs":{"host":"127.0.0.1","port":{{{wrong}}}}}""");
        Assert.True(st["ok"]!.GetValue<bool>());
        await WaitUntilAsync(() => !Obs.IsConnected, "OBS disconnected after the port change");
        Assert.Equal(wrong, JsonNode.Parse(File.ReadAllText(file))!["obs"]!["port"]!.GetValue<int>());
        st = await SettingsAsync(http, $$$"""{"obs":{"port":{{{_obs.Port}}}}}""");
        await WaitUntilAsync(() => Obs.IsConnected, "OBS connected again on the right port");

        // A wrong password: refused by OBS; the page only learns that one is saved.
        await SettingsAsync(http, """{"obs":{"password":"not-it"}}""");
        await WaitUntilAsync(() => Obs.Status == "auth-failed", "OBS refusing the password");
        st = await SettingsAsync(http);
        Assert.True(st["obs"]!["passwordSet"]!.GetValue<bool>());
        Assert.Equal("auth-failed", st["obs"]!["status"]!.GetValue<string>());
        Assert.DoesNotContain("not-it", st.ToJsonString());
        Assert.DoesNotContain("not-it", System.Text.Encoding.UTF8.GetString(Kopche.Core.Backup.SettingsFiles.Read(_configDir)["settings.json"])); // never in backups
        await SettingsAsync(http, """{"obs":{"password":"secret"}}""");
        await WaitUntilAsync(() => Obs.IsConnected, "OBS connected with the right password");

        // Off: grey OBS keys, no tries; on again: connected.
        await SettingsAsync(http, """{"obs":{"enabled":false}}""");
        await WaitUntilAsync(() => Obs.Status == "disabled", "OBS off");
        var tries = _obs.Connections;
        await Task.Delay(800);
        Assert.Equal(tries, _obs.Connections);
        await SettingsAsync(http, """{"obs":{"enabled":true}}""");
        await WaitUntilAsync(() => Obs.IsConnected, "OBS on again");

        // "Use automatic" forgets the saved password.
        st = await SettingsAsync(http, """{"obs":{"passwordAuto":true}}""");
        Assert.False(st["obs"]!["passwordSet"]!.GetValue<bool>());
        Assert.Equal((false, "settings.invalid"), ((await SettingsAsync(http, """{"obs":{"host":"my pc/obs"}}"""))["ok"]!.GetValue<bool>(),
            (await SettingsAsync(http, """{"obs":{"host":"my pc/obs"}}"""))["code"]!.GetValue<string>()));
        Assert.Equal("settings.unavailable", (await SettingsAsync(http, """{"startWithWindows":true}"""))["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Deck_port_is_saved_for_the_next_start_and_checked()
    {
        using var http = PcEditor();
        Assert.Equal("settings.invalid", (await SettingsAsync(http, """{"port":80}"""))["code"]!.GetValue<string>());
        Assert.Equal("settings.port-busy", (await SettingsAsync(http, $$$"""{"port":{{{_obs.Port}}}}"""))["code"]!.GetValue<string>());
        var next = FreePort();
        var st = await SettingsAsync(http, $$$"""{"port":{{{next}}}}""");
        Assert.Equal((next, _host.Port, 48200, true), (st["port"]!.GetValue<int>(), st["portInUse"]!.GetValue<int>(),
            st["portDefault"]!.GetValue<int>(), st["restartNeeded"]!.GetValue<bool>()));
        Assert.Equal(_host.Port, _host.Options.Port); // used from the next start only
    }

    [Fact]
    public async Task Language_waits_for_a_restart_and_a_broken_file_stops_restart_and_changes()
    {
        var file = Path.Combine(_configDir, "settings.json");
        using var http = PcEditor();
        var st = await SettingsAsync(http, """{"language":"ru"}""");
        Assert.Equal(("ru", "auto", true), (st["language"]!.GetValue<string>(), st["languageInUse"]!.GetValue<string>(), st["restartNeeded"]!.GetValue<bool>()));
        Assert.Contains("\"language\": \"ru\"", File.ReadAllText(file));
        Assert.Equal("settings.unknown", (await SettingsAsync(http, """{"language":"de"}"""))["code"]!.GetValue<string>());
        // Like any other settings change, the first one after a quiet time makes a restore point (the state before it).
        var points = _host.Services.GetRequiredService<Kopche.Core.Backup.BackupService>().Points;
        await WaitUntilAsync(() => points.All().Any(p => p.Manifest.Detail == "section:settings"), "a restore point for the Settings page");
        Assert.Equal("Before editing · Settings", Kopche.Core.Backup.BackupService.Label(points.All().First(p => p.Manifest.Detail == "section:settings").Manifest, "en"));

        var asked = 0;
        _host.RestartRequested += () => Interlocked.Increment(ref asked);
        var ok = JsonNode.Parse(await (await http.PostAsync("/edit/api/restart?locale=en", null)).Content.ReadAsStringAsync())!;
        Assert.True(ok["ok"]!.GetValue<bool>());
        await WaitUntilAsync(() => asked == 1, "the restart to be asked for");

        // A mistake in the file (a missing comma after "dryRun"): no restart, a clear message, nothing written.
        var broken = File.ReadAllText(file).Replace("\"dryRun\": false,", "\"dryRun\": false");
        File.WriteAllText(file, broken);
        var no = JsonNode.Parse(await (await http.PostAsync("/edit/api/restart?locale=en", null)).Content.ReadAsStringAsync())!;
        Assert.Equal((false, "settings.broken"), (no["ok"]!.GetValue<bool>(), no["code"]!.GetValue<string>()));
        Assert.Contains("line 6", no["message"]!.GetValue<string>());
        Assert.Contains("ред 6", _host.RequestRestart("bg")!);
        await Task.Delay(400);
        Assert.Equal(1, asked);
        var change = await SettingsAsync(http, """{"risky":{"id":"run","on":true}}""");
        Assert.Equal("settings.broken", change["code"]!.GetValue<string>());
        Assert.Equal(broken, File.ReadAllText(file));
        Assert.False(Opts.PluginsEnabled.GetValueOrDefault("run"));
    }


    [Fact]
    public async Task Http_request_succeeds_on_2xx_and_explains_other_answers()
    {
        OneKey($$"""[{ "do": "http.request", "url": "http://127.0.0.1:{{_host.Port}}/info" }]""");
        using var deck = await ConnectAsync();
        await deck.SendAsync(KeyPress("h-1"));
        Assert.Equal("done", (await FinalAsync(deck)).Status);

        OneKey($$"""[{ "do": "http.request", "url": "http://127.0.0.1:{{_host.Port}}/nope", "method": "post", "body": { "a": 1 } }]""");
        await deck.ReceiveUntilAsync(m => m is StateSnapshotMessage);
        await deck.SendAsync(KeyPress("h-2"));
        var st = await FinalAsync(deck);
        Assert.Equal("http.failed", st.Error!.Code);
        Assert.Contains("404", st.Error.Message);
    }

    [Fact]
    public async Task Clipboard_is_on_by_default_keys_and_text_need_opt_in()
    {
        OneKey("""[{ "do": "remember", "name": "who", "value": "'Ivo'" }, { "do": "clipboard.set", "text": "hi $who" }, { "do": "keys.send", "keys": "ctrl+v" }]""");
        using var deck = await ConnectAsync();
        await deck.SendAsync(KeyPress("c-1"));
        var st = await FinalAsync(deck);
        // M19: a key with a turned-off step runs nothing at all (the clipboard is not touched either).
        Assert.Equal(("plugin.disabled", null, "keys.send"), (st.Error!.Code, st.Error.Step, st.Error.Action));
        Assert.Null(_input.Clipboard);
        OneKey("""[{ "do": "remember", "name": "who", "value": "'Ivo'" }, { "do": "clipboard.set", "text": "hi $who" }]""");
        await deck.ReceiveUntilAsync(m => m is StateSnapshotMessage);
        await deck.SendAsync(KeyPress("c-0"));
        Assert.Equal("done", (await FinalAsync(deck)).Status);
        Assert.Equal("hi Ivo", _input.Clipboard); // the clipboard is on by default

        Opts.PluginsEnabled["keys.send"] = true;
        Opts.PluginsEnabled["text.type"] = true;
        OneKey("""[{ "do": "keys.send", "keys": "ctrl+v" }, { "do": "text.type", "text": "gg" }]""");
        await deck.ReceiveUntilAsync(m => m is StateSnapshotMessage);
        await deck.SendAsync(KeyPress("c-2"));
        Assert.Equal("done", (await FinalAsync(deck)).Status);
        Assert.Equal(["keys:ctrl+v", "text:gg"], _input.Sent);
    }

    [Fact]
    public async Task Shutdown_waits_its_delay_and_a_long_press_cancels_it()
    {
        Opts.PluginsEnabled["system.shutdown"] = true;
        OneKey("""[{ "do": "system.shutdown", "delaySec": 30 }]""");
        using var deck = await ConnectAsync();
        deck.KeepAlive();
        await deck.SendAsync(KeyPress("s-1"));
        await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "pending" });
        await Task.Delay(300);
        await deck.SendAsync(KeyPress("s-2", "long"));
        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { PressId: "s-1", Status: "cancelled" or "done" or "error" });
        Assert.Equal("cancelled", ((ActionStatusMessage)msgs[^1]).Status);
        Assert.Empty(_system.PowerActions);
    }

    [Fact]
    public async Task Dry_run_never_calls_risky_actions()
    {
        Opts.PluginsEnabled["system.restart"] = true;
        OneKey("""[{ "do": "system.restart" }]""");
        using var deck = await ConnectAsync();
        var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_host.TestPort}") };
        (await http.PostAsync("/test/dry-run?on=true", null)).EnsureSuccessStatusCode();
        await deck.SendAsync(KeyPress("d-1"));
        Assert.Equal("done", (await FinalAsync(deck)).Status);
        Assert.Empty(_system.PowerActions);
    }

    // ---------- M5: recipes ----------

    private AgentOptions Opts => _host.Services.GetRequiredService<AgentOptions>();

    private void Roles(params (string role, string scene)[] roles)
    {
        // Scene slots (M12) are set up in the editors; here straight on the service.
        var slots = _host.Services.GetRequiredService<Kopche.Plugins.Obs.ObsSlots>();
        foreach (var s in slots.All) slots.SetScene(s.Id, null);
        foreach (var (r, s) in roles) slots.SetScene(r, s);
        _host.Hub.Poke();
    }

    [Fact]
    public async Task Brb_remembers_the_scene_mutes_the_mic_and_goes_back()
    {
        Roles(("main", "Main"), ("brb", "BRB"));
        await _obs.SwitchSceneAsync("Starting soon");
        using var deck = await ConnectAsync();

        await deck.SendAsync(StreamPress("b-1", "brb"));
        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" or "error" });
        Assert.Equal("done", ((ActionStatusMessage)msgs[^1]).Status);
        Assert.Equal("BRB", _obs.Scene);
        Assert.True(_audio.Endpoints["mic"].Muted);
        Assert.Contains(msgs.OfType<StateUpdateMessage>(), u => u.Vars?.TryGetValue("prev", out var v) == true && v?.GetString() == "Starting soon");
        Assert.Contains(msgs.OfType<StateUpdateMessage>(), u => u.Keys?.TryGetValue("brb", out var k) == true && k!.Look == "on");
        Assert.Equal([1, 2, 3], msgs.OfType<ActionStatusMessage>().Where(s => s.Status == "running").Select(s => s.Step!.Value).Distinct());

        await deck.SendAsync(StreamPress("b-2", "brb")); // back to where we were, mic on
        msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" or "error" });
        Assert.Equal("done", ((ActionStatusMessage)msgs[^1]).Status);
        Assert.Equal("Starting soon", _obs.Scene);
        Assert.False(_audio.Endpoints["mic"].Muted);
    }

    [Fact]
    public async Task Brb_without_a_chosen_scene_says_so()
    {
        Roles(("main", "Main"));
        using var deck = await ConnectAsync();
        await deck.SendAsync(StreamPress("b-3", "brb"));
        var error = (ActionStatusMessage)(await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "error" }))[^1];
        Assert.Equal(("obs.role-not-set", 2, "obs.scene"), (error.Error!.Code, error.Error.Step, error.Error.Action));
        Assert.Equal("Main", _obs.Scene);
    }

    [Fact]
    public async Task Go_live_is_three_quick_steps_on_the_starting_scene_and_turns_red()
    {
        Roles(("starting", "Starting soon"), ("main", "Main"));
        using var deck = await ConnectAsync();
        _audio.ExternalMute("mic", true);
        await deck.SendAsync(StreamPress("g-1", "go_live"));
        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" or "error" });
        Assert.Equal("done", ((ActionStatusMessage)msgs[^1]).Status);
        var running = msgs.OfType<ActionStatusMessage>().Where(s => s.Status == "running").ToList();
        Assert.Equal([1, 2, 3], running.Select(s => s.Step!.Value).Distinct());
        Assert.All(running, s => Assert.Equal(3, s.Steps));
        Assert.Equal("Пускане", running.First(s => s.Step == 2).Text); // test deck locale is bg
        Assert.True(_obs.Streaming);
        Assert.Equal("Starting soon", _obs.Scene); // no automatic switch to Main: the user switches scenes
        Assert.False(_audio.Endpoints["mic"].Muted);
        Assert.Contains(msgs.OfType<StateUpdateMessage>(), u => u.Keys?.TryGetValue("go_live", out var k) == true && k!.Look == "on");
    }

    [Fact]
    public async Task Go_live_without_a_starting_scene_just_starts_the_stream()
    {
        Roles(("main", "Main"));
        using var deck = await ConnectAsync();
        await deck.SendAsync(StreamPress("g-4", "go_live"));
        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" or "error" });
        Assert.Equal("done", ((ActionStatusMessage)msgs[^1]).Status);
        Assert.True(_obs.Streaming);
        Assert.Equal("Main", _obs.Scene); // scene untouched
    }

    [Fact]
    public async Task Stop_counts_down_on_the_ending_scene_and_long_press_cancels()
    {
        Roles(("ending", "Ending"));
        await _obs.SetStreamingAsync(true);
        using var deck = await ConnectAsync();
        deck.KeepAlive();
        await deck.SendAsync(StreamPress("g-2", "go_live"));
        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "running", Step: 2 } s && s.Text!.StartsWith("9s"));
        Assert.Equal("9s · Край…", ((ActionStatusMessage)msgs[^1]).Text);
        // One progress message per second, not a flood (a 0 ms timer wait once made it spin).
        Assert.InRange(msgs.OfType<ActionStatusMessage>().Count(m => m is { Status: "running", Step: 2 }), 2, 5); // if + wait + 10s + 9s
        Assert.Equal("Ending", _obs.Scene);

        await deck.SendAsync(StreamPress("g-3", "go_live") with { Kind = "long" });
        msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { PressId: "g-2", Status: "cancelled" or "done" or "error" });
        Assert.Equal("cancelled", ((ActionStatusMessage)msgs[^1]).Status);
        Assert.True(_obs.Streaming); // cancelled before "Stop stream"
    }

    [Fact]
    public async Task A_role_follows_its_scene_when_it_is_renamed_in_OBS()
    {
        Roles(("starting", "Starting soon"));
        using var deck = await ConnectAsync();
        await deck.SendAsync(StreamPress("rn-1", "go_live"));
        await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { PressId: "rn-1", Status: "done" or "error" });
        await _obs.SetStreamingAsync(false);
        await deck.SendAsync(StreamPress("rn-0", SceneMain));
        await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { PressId: "rn-0", Status: "done" or "error" });
        Assert.Equal("Main", _obs.Scene);

        await _obs.RenameSceneAsync("Starting soon", "Скоро започваме"); // settings.json still says "Starting soon"
        await Task.Delay(300);
        await deck.SendAsync(StreamPress("rn-2", "go_live"));
        var st = (ActionStatusMessage)(await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { PressId: "rn-2", Status: "done" or "error" }))[^1];
        Assert.Equal("done", st.Status);
        Assert.Equal("Скоро започваме", _obs.Scene);
    }

    /// <summary>M12: adds a key with one OBS show action (made like the editors make it) and returns its id.</summary>
    private static async Task<string> AddShowKeyAsync(TestDeck deck, JsonObject action)
    {
        var add = await EditAsync(deck, Op("add") with { ProfileId = "stream", PageId = "p1", Key = new EditKey("Show", Action: action) });
        Assert.True(add.Ok, add.Error?.Message);
        var id = add.Data!["keyId"]!.GetValue<string>();
        // The layout reloads a moment after the save: wait until the deck has the new key.
        await deck.ReceiveUntilAsync(m => m is LayoutMessage l && l.Profiles.Any(p => p.Pages.Any(pg => pg.Keys.Any(k => k.Id == id))));
        return id;
    }

    private static void AssertDone(ActionStatusMessage s) => Assert.True(s.Status == "done", $"{s.Status} {s.Error?.Code} {s.Error?.Step} {s.Error?.Action} {s.Error?.Message}");

    private static async Task<ActionStatusMessage> PressAndWaitAsync(TestDeck deck, string pressId, string keyId, string kind = "tap")
    {
        await deck.SendAsync(StreamPress(pressId, keyId) with { Kind = kind });
        return (ActionStatusMessage)(await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { PressId: var p, Status: "done" or "error" or "cancelled" } && p == pressId))[^1];
    }

    [Fact]
    public async Task Go_live_starts_on_the_chosen_slot_and_shows_the_ending_slot_before_stopping()
    {
        Roles(("starting", "Starting soon"), ("ending", "Ending"));
        _audio.ExternalMute("mic", true);
        using var deck = await ConnectAsync();
        deck.KeepAlive();
        var key = await AddShowKeyAsync(deck, new JsonObject { ["do"] = "obs.golive", ["seconds"] = 2 });
        var detail = await EditAsync(deck, Op("key") with { KeyId = key });
        Assert.Equal("simple", detail.Data!["kind"]!.GetValue<string>()); // the full form, settings included

        AssertDone(await PressAndWaitAsync(deck, "gl-1", key));
        Assert.True(_obs.Streaming);
        Assert.Equal("Starting soon", _obs.Scene);
        Assert.False(_audio.Endpoints["mic"].Muted);

        await deck.SendAsync(StreamPress("gl-2", key));
        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { PressId: "gl-2", Status: "done" or "error" });
        Assert.Equal("done", ((ActionStatusMessage)msgs[^1]).Status);
        Assert.Contains(msgs.OfType<ActionStatusMessage>(), s => s.Text?.StartsWith("2s") == true); // the countdown shows on the key
        Assert.False(_obs.Streaming);
        Assert.Equal("Ending", _obs.Scene);
    }

    [Fact]
    public async Task Go_live_can_stay_on_the_current_scene_and_stop_right_away()
    {
        Roles(("starting", "Starting soon"), ("ending", "Ending"));
        using var deck = await ConnectAsync();
        var key = await AddShowKeyAsync(deck, new JsonObject { ["do"] = "obs.golive", ["start"] = "stay", ["end"] = "now", ["mic"] = false });
        AssertDone(await PressAndWaitAsync(deck, "gs-1", key));
        Assert.Equal(("Main", true), (_obs.Scene, _obs.Streaming));
        AssertDone(await PressAndWaitAsync(deck, "gs-2", key));
        Assert.Equal(("Main", false), (_obs.Scene, _obs.Streaming));
    }

    [Fact]
    public async Task Brb_action_goes_back_where_you_were_or_to_a_chosen_slot()
    {
        Roles(("main", "Main"), ("brb", "BRB"), ("ending", "Ending"));
        await _obs.SwitchSceneAsync("Starting soon");
        using var deck = await ConnectAsync();
        var back = await AddShowKeyAsync(deck, new JsonObject { ["do"] = "obs.brb" });
        AssertDone(await PressAndWaitAsync(deck, "bb-1", back));
        Assert.Equal("BRB", _obs.Scene);
        Assert.True(_audio.Endpoints["mic"].Muted);
        AssertDone(await PressAndWaitAsync(deck, "bb-2", back));
        Assert.Equal("Starting soon", _obs.Scene); // where I was
        Assert.False(_audio.Endpoints["mic"].Muted);

        var toSlot = await AddShowKeyAsync(deck, new JsonObject { ["do"] = "obs.brb", ["back"] = "ending", ["mute"] = false });
        AssertDone(await PressAndWaitAsync(deck, "bb-3", toSlot));
        Assert.False(_audio.Endpoints["mic"].Muted); // mute: no
        AssertDone(await PressAndWaitAsync(deck, "bb-4", toSlot));
        Assert.Equal("Ending", _obs.Scene);

        Roles(("main", "Main"));
        var st = await PressAndWaitAsync(deck, "bb-5", back);
        Assert.Equal(("error", "obs.role-not-set"), (st.Status, st.Error!.Code)); // no BRB scene chosen: says so
    }

    [Fact]
    public async Task Slot_key_shows_its_scene_and_is_amber_while_live()
    {
        var slots = _host.Services.GetRequiredService<Kopche.Plugins.Obs.ObsSlots>();
        var gameplay = slots.Add("Gameplay");
        slots.SetScene(gameplay, "BRB");
        using var deck = await ConnectAsync();
        var key = await AddShowKeyAsync(deck, new JsonObject { ["do"] = "obs.slot", ["slot"] = gameplay });
        await deck.SendAsync(StreamPress("sl-1", key));
        var msgs = await deck.ReceiveUntilAsync(m => m is StateUpdateMessage u && u.Keys?.TryGetValue(key, out var k) == true && k!.Look == "on");
        Assert.Equal("BRB", _obs.Scene);

        // The slot list in the forms offers the extra first choice where it makes sense.
        var opts = await EditAsync(deck, Op("options") with { Source = "obs.slots.back" });
        Assert.Equal("back", opts.Data!["options"]![0]!["value"]!.GetValue<string>());
    }

    [Fact]
    public async Task An_old_go_live_key_opens_as_the_action_and_becomes_it_when_saved()
    {
        using var deck = await ConnectAsync();
        var detail = await EditAsync(deck, Op("key") with { KeyId = "go_live" });
        Assert.Equal(("simple", "obs.golive"), (detail.Data!["kind"]!.GetValue<string>(), detail.Data["action"]!["do"]!.GetValue<string>()));

        var form = new EditKey(detail.Data["label"]!.GetValue<string>(), detail.Data["icon"]!.GetValue<string>(),
            Action: new JsonObject { ["do"] = "obs.golive", ["start"] = "stay" });
        Assert.True((await EditAsync(deck, Op("update") with { KeyId = "go_live", Key = form })).Ok);
        await deck.ReceiveUntilAsync(m => m is LayoutMessage); // the reloaded layout runs the new action
        var def = JsonNode.Parse(File.ReadAllText(Path.Combine(Opts.ConfigDir, "layouts", "default.json")))!["keys"]!["go_live"]!;
        Assert.Null(def["template"]);
        Assert.Equal("stay", def["actions"]![0]!["start"]!.GetValue<string>());
        Assert.Equal("obs.streaming", def["state"]!.GetValue<string>());
        Assert.NotNull(def["label"]!["bg"]); // the name in every language is kept
        Assert.Equal("red", def["looks"]!["on"]!["color"]!.GetValue<string>());

        AssertDone(await PressAndWaitAsync(deck, "ol-1", "go_live"));
        Assert.Equal(("Main", true), (_obs.Scene, _obs.Streaming)); // stayed on the scene that was on
    }

    [Fact]
    public async Task Obs_scenes_section_sets_adds_renames_and_deletes_slots()
    {
        using var deck = await ConnectAsync();
        EditorMessage Change(JsonObject c) => Op("section-change") with { Source = "obs.scenes", Change = c };
        var slotsFile = Path.Combine(Opts.ConfigDir, "obs-slots.json");

        var get = await EditAsync(deck, Op("section") with { Source = "obs.scenes" });
        Assert.True(get.Ok, get.Error?.Message);
        Assert.Equal(["starting", "main", "brb", "ending"], get.Data!["slots"]!.AsArray().Select(s => s!["id"]!.GetValue<string>()).Take(4));
        Assert.Equal("Начало", get.Data["slots"]![0]!["name"]!.GetValue<string>()); // the deck speaks Bulgarian
        Assert.Contains("BRB", get.Data["scenes"]!.AsArray().Select(s => s!.GetValue<string>()));

        var add = await EditAsync(deck, Change(new JsonObject { ["action"] = "add", ["name"] = "Gameplay" }));
        Assert.True(add.Ok, add.Error?.Message);
        var id = add.Data!["slot"]!.GetValue<string>();
        Assert.True((await EditAsync(deck, Change(new JsonObject { ["action"] = "set", ["slot"] = id, ["scene"] = "Main" }))).Ok);
        Assert.Equal("Main", _host.Services.GetRequiredService<Kopche.Plugins.Obs.ObsSlots>().Resolve(id));
        Assert.Contains("Gameplay", File.ReadAllText(slotsFile));
        // Bug 2026-12-04: the slots once shared obs-scenes.json with the scene-key cache, which wrote over them as soon as
        // OBS's scene list changed. A scene change must leave the slots alone.
        await _obs.RenameSceneAsync("Ending", "Outro");
        await Task.Delay(300);
        Assert.Contains("Gameplay", File.ReadAllText(slotsFile));
        Assert.Equal("Main", _host.Services.GetRequiredService<Kopche.Plugins.Obs.ObsSlots>().Resolve(id));

        // The slot list for the Go live / BRB forms names the slot and its scene.
        var opts = await EditAsync(deck, Op("options") with { Source = "obs.slots" });
        Assert.Contains(opts.Data!["options"]!.AsArray(), o => o!["value"]!.GetValue<string>() == id && o["label"]!.GetValue<string>() == "Gameplay (Main)");

        Assert.Equal("edit.invalid", (await EditAsync(deck, Change(new JsonObject { ["action"] = "set", ["slot"] = id, ["scene"] = "Nope" }))).Error!.Code);
        Assert.Equal("edit.invalid", (await EditAsync(deck, Change(new JsonObject { ["action"] = "delete", ["slot"] = "brb" }))).Error!.Code);
        Assert.True((await EditAsync(deck, Change(new JsonObject { ["action"] = "rename", ["slot"] = id, ["name"] = "Just chatting" }))).Ok);
        Assert.Contains("Just chatting", File.ReadAllText(slotsFile));
        Assert.True((await EditAsync(deck, Change(new JsonObject { ["action"] = "delete", ["slot"] = id }))).Ok);
        Assert.DoesNotContain(id, File.ReadAllText(slotsFile));
        Assert.Equal("edit.not-found", (await EditAsync(deck, Op("section") with { Source = "nope.nope" })).Error!.Code);
    }

    [Fact]
    public async Task Nested_recipe_if_variables_and_page_switch()
    {
        var layout = JsonNode.Parse("""
        {
          "name": "t",
          "profiles": [
            { "id": "a", "name": "A", "pages": [{ "id": "p1", "keys": ["k"] }] },
            { "id": "b", "name": "B", "pages": [{ "id": "p1", "keys": [] }, { "id": "extra", "keys": [] }] }
          ],
          "keys": {
            "k": { "label": "K", "actions": [
              { "do": "remember", "name": "who", "value": "'Ending'" },
              { "do": "recipe", "name": "to-scene", "params": { "target": "$who" } },
              { "do": "if", "cond": "obs.scene == $who", "then": [{ "do": "page.switch", "page": "extra" }], "else": [{ "do": "nope" }] }
            ] }
          }
        }
        """)!.AsObject();
        var recipes = new Dictionary<string, JsonObject>
        {
            ["to-scene"] = JsonNode.Parse("""{ "actions": [{ "do": "obs.scene", "scene": "$target" }] }""")!.AsObject(),
        };
        _host.Server.ReplaceLayout(LayoutConfig.FromJson(layout, recipes));
        using var deck = await ConnectAsync();
        await deck.SendAsync(new PressMessage { Id = "n-1", KeyId = "k", ProfileId = "a", PageId = "p1", Kind = "tap", Ts = 1 });
        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" or "error" });
        Assert.Equal("done", ((ActionStatusMessage)msgs[^1]).Status);
        Assert.Equal("Ending", _obs.Scene);
        var nav = msgs.OfType<NavigateMessage>().Single();
        Assert.Equal(("b", "extra"), (nav.ProfileId, nav.PageId));
    }

    [Fact]
    public async Task A_recipe_calling_itself_stops_with_a_clear_error()
    {
        var layout = JsonNode.Parse("""
        { "name": "t", "profiles": [{ "id": "a", "name": "A", "pages": [{ "id": "p1", "keys": ["k"] }] }],
          "keys": { "k": { "actions": [{ "do": "recipe", "name": "loop" }] } } }
        """)!.AsObject();
        var recipes = new Dictionary<string, JsonObject> { ["loop"] = JsonNode.Parse("""{ "actions": [{ "do": "recipe", "name": "loop" }] }""")!.AsObject() };
        _host.Server.ReplaceLayout(LayoutConfig.FromJson(layout, recipes));
        using var deck = await ConnectAsync();
        await deck.SendAsync(new PressMessage { Id = "n-2", KeyId = "k", ProfileId = "a", PageId = "p1", Kind = "tap", Ts = 1 });
        var error = (ActionStatusMessage)(await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "error" }))[^1];
        Assert.Equal("recipe.too-deep", error.Error!.Code);
    }


    [Fact]
    public async Task Test_endpoint_can_force_a_state_value_and_lists_live_values()
    {
        using var deck = await ConnectAsync();
        var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_host.TestPort}") };
        (await http.PostAsJsonAsync("/test/state", new { key = "audio.mic.muted", value = true })).EnsureSuccessStatusCode();
        Assert.Equal("on", (await deck.ReceiveAsync<StateUpdateMessage>()).Keys!["mic"]!.Look);

        var values = await http.GetFromJsonAsync<JsonObject>("/test/values");
        Assert.True(values!["values"]!["audio.mic.muted"]!.GetValue<bool>());
        Assert.False(values["values"]!["obs.streaming"]!.GetValue<bool>());
        Assert.Equal("on", values["keys"]!["mic"]!.GetValue<string>());

        (await http.PostAsJsonAsync("/test/state", new { key = "audio.mic.muted", clear = true })).EnsureSuccessStatusCode();
        Assert.Equal("off", (await deck.ReceiveAsync<StateUpdateMessage>()).Keys!["mic"]!.Look);
    }

    [Fact]
    public async Task Now_playing_key_without_a_player()
    {
        using var deck = await ConnectAsync();
        Assert.Equal("off", deck.Snapshot!.Keys["playpause"].Look); // no media player → not playing
        Assert.Null(deck.Snapshot.Keys["playpause"].Label);
    }

    // ---------- M4: OBS (fake obs-websocket server) ----------

    private ObsClient Obs => _host.Services.GetRequiredService<ObsClient>();

    private const string SceneMain = "obs-scene-u-main", SceneStarting = "obs-scene-u-starting-soon";

    private static List<string> StreamKeyIds(TestDeck deck) =>
        deck.Layout!.Profiles.Single(p => p.Id == "stream").Pages[0].Keys.Select(k => k.Id).ToList();

    [Fact]
    public async Task Stream_page_has_one_key_per_obs_scene_in_obs_order()
    {
        using var deck = await ConnectAsync();
        var ids = StreamKeyIds(deck);
        Assert.Equal(["obs-scene-u-main", "obs-scene-u-brb", "obs-scene-u-starting-soon", "obs-scene-u-ending", "record"], ids.Take(5));
        var brb = deck.Layout!.Profiles.Single(p => p.Id == "stream").Pages[0].Keys.Single(k => k.Id == "obs-scene-u-brb");
        Assert.Equal(("BRB", "videocam"), (brb.Label, brb.Icon));
        Assert.True(File.Exists(Path.Combine(_configDir, "obs-scenes.json")));
    }

    [Fact]
    public async Task The_automatic_scene_entry_becomes_normal_keys_in_the_same_squares()
    {
        using var deck = await ConnectAsync();
        // Once OBS's scenes are known, the layout file has plain keys (same ids) instead of the generate entry.
        await WaitUntilAsync(() => !LayoutJson.Contains("\"generate\""), "the generate entry to be replaced");
        var page = JsonNode.Parse(LayoutJson)!["profiles"]!.AsArray().Single(p => p!["id"]!.GetValue<string>() == "stream")!["pages"]![0]!["keys"]!.AsArray();
        Assert.Equal(["obs-scene-u-main", "obs-scene-u-brb", "obs-scene-u-starting-soon", "obs-scene-u-ending", "record"], page.Take(5).Select(k => k!.GetValue<string>()));

        // They are normal keys now: editable and deletable like any other.
        Assert.Equal("simple", (await EditAsync(deck, Op("key") with { KeyId = SceneMain })).Data!["kind"]!.GetValue<string>());
    }

    [Fact]
    public async Task New_or_reordered_obs_scenes_leave_the_keys_alone_and_a_rename_is_followed()
    {
        using var deck = await ConnectAsync();
        await WaitUntilAsync(() => !LayoutJson.Contains("\"generate\""), "the generate entry to be replaced");
        await Task.Delay(300);
        List<string> FileStreamIds() => JsonNode.Parse(LayoutJson)!["profiles"]!.AsArray().Single(p => p!["id"]!.GetValue<string>() == "stream")!["pages"]![0]!["keys"]!.AsArray().Select(k => k!.ToJsonString()).ToList();
        var before = FileStreamIds();

        await _obs.AddSceneAsync("Chatting");          // a new scene: no key (its tick in "OBS scenes" adds one)
        _obs.MoveSceneSilently("Ending", 0);       // OBS's order changed: keys stay in their squares
        await Task.Delay(600);
        Assert.DoesNotContain("obs-scene-u-chatting", LayoutJson);

        await _obs.RenameSceneAsync("Main", "Test"); // renamed in OBS: the key follows (name, action)
        await WaitUntilAsync(() => LayoutJson.Contains("\"Test\""), "the key to follow the rename");
        await deck.ReceiveUntilAsync(m => m is LayoutMessage l && l.Profiles.Single(p => p.Id == "stream").Pages[0].Keys.Any(k => k.Label == "Test"));
        Assert.Equal(before, FileStreamIds()); // same keys in the same squares
        await deck.SendAsync(StreamPress("o-6", SceneMain));
        var done = (ActionStatusMessage)(await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { PressId: "o-6", Status: "done" or "error" }))[^1];
        Assert.Equal("done", done.Status);
        Assert.Equal("Test", _obs.Scene);
    }

    [Fact]
    public async Task Scene_ticks_add_and_remove_keys_and_a_missing_scene_shows_a_warning()
    {
        using var deck = await ConnectAsync();
        await WaitUntilAsync(() => !LayoutJson.Contains("\"generate\""), "the generate entry to be replaced");
        await _obs.AddSceneAsync("Chatting");
        await Task.Delay(300);
        EditorMessage Change(JsonObject c) => Op("section-change") with { Source = "obs.scenes", Change = c };

        var on = await EditAsync(deck, Change(new JsonObject { ["action"] = "key-on", ["scene"] = "Chatting", ["profileId"] = "work", ["pageId"] = "p1" }));
        Assert.True(on.Ok, on.Error?.Message);
        var chatKey = on.Data!["keyId"]!.GetValue<string>();
        Assert.Equal("obs-scene-u-chatting", chatKey);
        var work = JsonNode.Parse(LayoutJson)!["profiles"]!.AsArray().Single(p => p!["id"]!.GetValue<string>() == "work")!["pages"]![0]!["keys"]!.AsArray();
        Assert.Equal(chatKey, work[^1]!.GetValue<string>()); // the next free square; nothing else moved
        var sec = (await EditAsync(deck, Op("section") with { Source = "obs.scenes" })).Data!;
        Assert.Equal(chatKey, sec["keys"]!["Chatting"]![0]!.GetValue<string>());

        Assert.True((await EditAsync(deck, Change(new JsonObject { ["action"] = "key-off", ["scene"] = "Chatting" }))).Ok);
        Assert.DoesNotContain(chatKey, LayoutJson);

        // A scene deleted in OBS: its key turns grey with "!" and "OBS scenes" lists it as missing, with remove.
        await _obs.RemoveSceneAsync("Ending");
        var upd = await deck.ReceiveUntilAsync(m => m is StateUpdateMessage u && u.Keys?.TryGetValue("obs-scene-u-ending", out var k) == true && k!.Badge == "!");
        Assert.Equal("unavailable", ((StateUpdateMessage)upd[^1]).Keys!["obs-scene-u-ending"]!.Look);
        sec = (await EditAsync(deck, Op("section") with { Source = "obs.scenes" })).Data!;
        Assert.Equal("obs-scene-u-ending", sec["missing"]![0]!["keyId"]!.GetValue<string>());
        Assert.True((await EditAsync(deck, Change(new JsonObject { ["action"] = "remove-key", ["keyId"] = "obs-scene-u-ending" }))).Ok);
        Assert.DoesNotContain("obs-scene-u-ending", LayoutJson);
        Assert.Equal("edit.not-found", (await EditAsync(deck, Change(new JsonObject { ["action"] = "remove-key", ["keyId"] = "mic" }))).Error!.Code); // only scene keys
    }


    private static async Task WaitUntilAsync(Func<bool> cond, string what, int ms = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(ms);
        while (!cond())
        {
            if (DateTime.UtcNow > deadline) throw new Xunit.Sdk.XunitException($"timed out waiting for {what}");
            await Task.Delay(20);
        }
    }

    private static PressMessage StreamPress(string id, string key) =>
        new() { Id = id, KeyId = key, ProfileId = "stream", PageId = "p1", Kind = "tap", Ts = 1 };

    [Fact]
    public async Task Obs_connects_with_auth_and_the_current_scene_key_is_amber()
    {
        using var deck = await ConnectAsync();
        Assert.Equal("connected", deck.Snapshot!.Agent!.Obs);
        var looks = deck.Snapshot.Keys.ToDictionary(k => k.Key, k => k.Value.Look);
        var full = deck.Layout!;
        if (!looks.ContainsKey(SceneMain))
        {
            // OBS answered the hello, but its scene list came a moment after the snapshot: the scene keys follow.
            var msgs = await deck.ReceiveUntilAsync(m => m is StateUpdateMessage u && u.Keys?.ContainsKey(SceneMain) == true);
            full = msgs.OfType<LayoutMessage>().LastOrDefault() ?? full;
            foreach (var u in msgs.OfType<StateUpdateMessage>()) if (u.Keys != null) foreach (var (k, v) in u.Keys) looks[k] = v!.Look;
        }
        Assert.Equal("on", looks[SceneMain]);
        Assert.Equal("off", looks[SceneStarting]);
        Assert.Equal("off", looks["record"]);
        var layout = full.Profiles.Single(p => p.Id == "stream").Pages[0].Keys.Single(k => k.Id == SceneMain);
        Assert.Equal(("Main", "amber"), (layout.Label, layout.Looks!["on"].Color));
    }

    [Fact]
    public async Task Scene_key_switches_obs_and_the_amber_moves_before_done()
    {
        using var deck = await ConnectAsync();
        await deck.SendAsync(StreamPress("o-1", SceneStarting));
        var msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" or "error" });
        Assert.Equal("done", ((ActionStatusMessage)msgs[^1]).Status);
        var looks = msgs.OfType<StateUpdateMessage>().SelectMany(u => u.Keys!).ToDictionary(k => k.Key, k => k.Value!.Look);
        Assert.Equal(("on", "off"), (looks[SceneStarting], looks[SceneMain]));
        Assert.Equal("Starting soon", _obs.Scene);
    }

    [Fact]
    public async Task Recording_started_in_obs_turns_the_record_key_red()
    {
        using var deck = await ConnectAsync();
        await _obs.SetRecordingAsync(true); // the user clicks "Start Recording" in OBS
        var msgs = await deck.ReceiveUntilAsync(m => m is StateUpdateMessage u && u.Keys!.ContainsKey("record"));
        var record = ((StateUpdateMessage)msgs[^1]).Keys!["record"]!;
        Assert.Equal("on", record.Look);
        Assert.Matches(@"^0:0\d$", record.Value); // the running time shows on the key while it records
        var layout = deck.Layout!.Profiles.Single(p => p.Id == "stream").Pages[0].Keys.Single(k => k.Id == "record");
        Assert.Equal("red", layout.Looks!["on"].Color);

        // Tapping the red key stops it (off branch from the live state).
        await deck.SendAsync(StreamPress("o-2", "record"));
        msgs = await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "done" or "error" });
        Assert.Equal("done", ((ActionStatusMessage)msgs[^1]).Status);
        Assert.False(_obs.Recording);
        Assert.Contains(msgs.OfType<StateUpdateMessage>(), u => u.Keys!.TryGetValue("record", out var k) && k!.Look == "off");
        Assert.Contains(msgs.OfType<StateUpdateMessage>(), u => u.Keys!.TryGetValue("record", out var k) && k!.Look == "off" && k.Value == null);
        Assert.Contains("StopRecord", _obs.Requests);
    }

    [Fact]
    public async Task Obs_closing_greys_the_keys_and_taps_explain_then_it_reconnects()
    {
        using var deck = await ConnectAsync();
        await _obs.StopAsync();
        var msgs = await deck.ReceiveUntilAsync(m => m is StateSnapshotMessage);
        var snap = (StateSnapshotMessage)msgs[^1];
        Assert.Equal("not-running", snap.Agent!.Obs);
        Assert.Equal("unavailable", snap.Keys["record"].Look);
        Assert.Equal("unavailable", snap.Keys[SceneMain].Look);

        await deck.SendAsync(StreamPress("o-3", SceneMain));
        var error = (ActionStatusMessage)(await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "error" }))[^1];
        Assert.Equal("obs.not-running", error.Error!.Code);
        Assert.StartsWith("OBS не е свързан", error.Error.Message);

        await _obs.StartAsync(); // OBS started again → reconnect within the retry time
        msgs = await deck.ReceiveUntilAsync(m => m is StateSnapshotMessage s && s.Agent!.Obs == "connected");
        Assert.Equal("on", ((StateSnapshotMessage)msgs[^1]).Keys[SceneMain].Look);
    }

    [Fact]
    public async Task Unknown_scene_fails_with_a_clear_error()
    {
        using var deck = await ConnectAsync();
        _obs.Scenes.Remove("Starting soon");
        await deck.SendAsync(StreamPress("o-4", SceneStarting));
        var error = (ActionStatusMessage)(await deck.ReceiveUntilAsync(m => m is ActionStatusMessage { Status: "error" }))[^1];
        Assert.Equal(("obs.scene-not-found", "obs.scene"), (error.Error!.Code, error.Error.Action));
    }

    [Fact]
    public async Task Source_mute_state_is_fetched_on_demand_and_follows_obs_events()
    {
        var hub = _host.Hub;
        var r = new Kopche.Core.State.StateRef("obs.source.muted", "Mic/Aux");
        Assert.Same(Kopche.Core.State.Unavailable.Value, hub.Read(r)); // first read starts the lookup
        await WaitUntilAsync(() => hub.Read(r) is false, "lookup");
        await _obs.SetInputMuteAsync("Mic/Aux", true);
        await WaitUntilAsync(() => hub.Read(r) is true, "mute event");
    }

    [Fact]
    public async Task Wrong_password_is_reported_as_auth_failed()
    {
        await _obs.StopAsync();
        _obs.Password = "other";
        await _obs.StartAsync();
        await WaitUntilAsync(() => Obs.Status == ObsStatus.AuthFailed, "auth-failed");
        using var deck = await ConnectAsync();
        Assert.Equal("auth-failed", deck.Snapshot!.Agent!.Obs);
        Assert.Equal("unavailable", deck.Snapshot.Keys["record"].Look);
    }

    [Fact]
    public async Task Ping_gets_pong_and_a_stale_deck_gets_a_new_snapshot()
    {
        using var deck = await ConnectAsync();
        await deck.SendAsync(new PingMessage("h-1", 123, deck.Snapshot!.Seq));
        var pong = await deck.ReceiveAsync<PongMessage>();
        Assert.Equal(("h-1", 123L), (pong.Id, pong.Ts));

        // Deck claims to be ahead of the agent -> must be resynced.
        await deck.SendAsync(new PingMessage("h-2", 124, deck.Snapshot.Seq + 50));
        await deck.ReceiveAsync<PongMessage>();
        await deck.ReceiveAsync<StateSnapshotMessage>();
    }

    [Fact]
    public async Task Device_settings_change_the_grid()
    {
        using var deck = await ConnectAsync();
        await deck.SendAsync(new DeviceSettingsMessage(new Grid(4, 6), "portrait"));
        var layout = await deck.ReceiveAsync<LayoutMessage>();
        Assert.Equal(new Grid(4, 6), layout.Grid);
        await deck.ReceiveAsync<StateSnapshotMessage>();
    }

    [Fact]
    public async Task Profiles_shown_and_orientation_are_kept_per_device_across_reconnects()
    {
        using (var deck = await ConnectAsync("tabs"))
        {
            Assert.Equal("auto", deck.Layout!.Orientation);
            Assert.Null(deck.Layout.ProfilesShown); // default: the first 3
            await deck.SendAsync(new DeviceSettingsMessage(ProfilesShown: ["stream", "nope", "work"]));
            var layout = await deck.ReceiveAsync<LayoutMessage>();
            Assert.Equal(["work", "stream"], layout.ProfilesShown); // config order, unknown id dropped
            Assert.Equal(3, layout.Profiles.Count); // hidden ones stay reachable
            await deck.ReceiveAsync<StateSnapshotMessage>();
            await deck.SendAsync(new DeviceSettingsMessage(new Grid(6, 4), "portrait"));
            layout = await deck.ReceiveAsync<LayoutMessage>();
            Assert.Equal((new Grid(4, 6), "portrait"), (layout.Grid, layout.Orientation)); // fixed portrait: more rows
        }
        using var again = await ConnectAsync("tabs");
        Assert.Equal((new Grid(4, 6), "portrait"), (again.Layout!.Grid, again.Layout.Orientation));
        Assert.Equal(["work", "stream"], again.Layout.ProfilesShown);
        Assert.Equal("work", again.Layout.Active.ProfileId);
    }

    [Theory]
    [InlineData(1280, 2772, 480, "portrait", 3, 5)]   // Redmi (≈427 dp short side)
    [InlineData(2772, 1280, 480, "landscape", 5, 3)]
    [InlineData(1200, 1920, 240, "portrait", 5, 7)]   // 8" tablet, 800 dp short side
    [InlineData(1920, 1200, 320, "landscape", 6, 4)]  // 600 dp
    [InlineData(2560, 1600, 240, "landscape", 7, 5)]  // 10" tablet, 1066 dp
    public void Default_grid_fits_phones_and_tablets(int w, int h, int dpi, string o, int cols, int rows)
    {
        Assert.Equal(new Grid(cols, rows), Kopche.Core.Server.DeckServer.DefaultGrid(new ScreenInfo(w, h, dpi, o)));
    }

    [Fact]
    public async Task Same_device_reconnecting_replaces_the_old_session()
    {
        using var first = await ConnectAsync("same");
        using var second = await ConnectAsync("same");
        var close = await first.ReceiveCloseAsync();
        Assert.Equal(4409, (int)close!);
        Assert.Single(_host.Server.Sessions, s => s.DeviceId == first.DeviceId);
    }

    [Fact]
    public async Task Quit_tells_decks_immediately_with_close_1001()
    {
        using var deck = await ConnectAsync("d-quit");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var stop = _host.StopAsync();
        var close = await deck.ReceiveCloseAsync();
        Assert.Equal(WebSocketCloseStatus.EndpointUnavailable, close);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"deck told after {sw.ElapsedMilliseconds} ms");
        await stop;
        Assert.True(sw.ElapsedMilliseconds < 4000, $"stop took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Message_before_auth_is_rejected()
    {
        using var deck = await ConnectAsync(auth: false);
        await deck.SendAsync(new PingMessage("h-1", 1, 0));
        var err = await deck.ReceiveAsync<AuthErrorMessage>();
        Assert.Equal("not-authenticated", err.Code);
        Assert.Equal(4401, (int)(await deck.ReceiveCloseAsync())!);
    }

    [Fact]
    public async Task No_auth_within_handshake_timeout_closes_the_socket()
    {
        using var deck = await ConnectAsync(auth: false);
        var err = await deck.ReceiveAsync<AuthErrorMessage>(TimeSpan.FromSeconds(5));
        Assert.Equal("handshake-timeout", err.Code);
        Assert.Equal(4408, (int)(await deck.ReceiveCloseAsync())!);
    }

    [Fact]
    public async Task Silent_deck_is_dropped_after_missed_pings()
    {
        using var deck = await ConnectAsync("d-silent");
        Assert.Single(_host.Server.Sessions);
        // interval 500 ms -> dropped after ~3*500+1500 ms without pings
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (_host.Server.Sessions.Count > 0 && DateTime.UtcNow < deadline) await Task.Delay(100);
        Assert.Empty(_host.Server.Sessions);
    }

    [Fact]
    public async Task Unknown_message_type_is_ignored()
    {
        using var deck = await ConnectAsync();
        await deck.SendRawAsync("""{"type":"teleport","v":1}""");
        await deck.SendAsync(new PingMessage("h-9", 9, deck.Snapshot!.Seq));
        Assert.Equal("h-9", (await deck.ReceiveAsync<PongMessage>()).Id);
    }

    [Fact]
    public async Task Test_endpoint_is_only_on_the_test_port()
    {
        var http = new HttpClient();
        var onDeckPort = await http.GetAsync($"http://127.0.0.1:{_host.Port}/test/health");
        Assert.Equal(HttpStatusCode.NotFound, onDeckPort.StatusCode);
        var health = await http.GetFromJsonAsync<JsonObject>($"http://127.0.0.1:{_host.TestPort}/test/health");
        Assert.True(health!["ok"]!.GetValue<bool>());
    }

    // ---------- pairing & tokens (M2) ----------

    [Fact]
    public async Task Pairing_creates_a_device_whose_token_works_on_a_new_socket()
    {
        using (var first = await ConnectAsync("p1")) { }
        var dev = Assert.Single(_host.Server.Registry.All);
        Assert.Equal("Redmi", dev.Name);
        Assert.DoesNotContain(_creds["p1"].token, File.ReadAllText(Path.Combine(_configDir, "devices.json"))); // only the hash is stored
        using var again = await ConnectAsync("p1");
        Assert.Equal(dev.DeviceId, again.DeviceId);
    }

    [Fact]
    public async Task Pairing_secret_works_only_once()
    {
        var secret = SecretOf(_host.Server.CreatePairingOffer().Uri);
        using (var a = await OpenAsync()) await PairAsync(a, secret);
        using var b = await OpenAsync();
        await b.SendAsync(new PairRequestMessage { PairingSecret = secret, AppVersion = "0.1.0", Protocol = 1, Device = Redmi, Screen = RedmiScreen });
        Assert.Equal("pairing-invalid", (await b.ReceiveAsync<AuthErrorMessage>()).Code);
        Assert.Equal(4401, (int)(await b.ReceiveCloseAsync())!);
    }

    [Fact]
    public async Task New_qr_code_invalidates_the_old_one()
    {
        var old = SecretOf(_host.Server.CreatePairingOffer().Uri);
        _host.Server.CreatePairingOffer();
        using var deck = await OpenAsync();
        await deck.SendAsync(new PairRequestMessage { PairingSecret = old, AppVersion = "0.1.0", Protocol = 1, Device = Redmi, Screen = RedmiScreen });
        Assert.Equal("pairing-invalid", (await deck.ReceiveAsync<AuthErrorMessage>()).Code);
    }

    [Fact]
    public async Task Wrong_token_and_unknown_device_are_rejected()
    {
        using (await ConnectAsync("known")) { }
        using var bad = await OpenAsync();
        await bad.SendAsync(new AuthMessage { DeviceId = _creds["known"].id, Token = "nope-nope-nope", AppVersion = "0.1.0", Protocol = 1, Device = Redmi, Screen = RedmiScreen, Transport = "usb" });
        Assert.Equal("bad-token", (await bad.ReceiveAsync<AuthErrorMessage>()).Code);

        using var unknown = await OpenAsync();
        await unknown.SendAsync(new AuthMessage { DeviceId = "d-ghost", Token = "x", AppVersion = "0.1.0", Protocol = 1, Device = Redmi, Screen = RedmiScreen, Transport = "usb" });
        Assert.Equal("unknown-device", (await unknown.ReceiveAsync<AuthErrorMessage>()).Code);
    }

    [Fact]
    public async Task Revoke_kicks_the_connected_deck_and_its_token_stops_working()
    {
        using var deck = await ConnectAsync("victim");
        Assert.True(_host.Server.Revoke(deck.DeviceId!));
        Assert.Equal("revoked", (await deck.ReceiveAsync<AuthErrorMessage>()).Code);
        Assert.Equal(4401, (int)(await deck.ReceiveCloseAsync())!);

        using var retry = await OpenAsync();
        await retry.SendAsync(new AuthMessage { DeviceId = _creds["victim"].id, Token = _creds["victim"].token, AppVersion = "0.1.0", Protocol = 1, Device = Redmi, Screen = RedmiScreen, Transport = "usb" });
        Assert.Equal("unknown-device", (await retry.ReceiveAsync<AuthErrorMessage>()).Code);
    }

    [Fact]
    public async Task Grid_choice_is_remembered_in_devices_json()
    {
        using (var deck = await ConnectAsync("grid"))
        {
            await deck.SendAsync(new DeviceSettingsMessage(new Grid(4, 6), "portrait"));
            await deck.ReceiveAsync<LayoutMessage>();
        }
        var reloaded = new Kopche.Core.Devices.DeviceRegistry(_configDir);
        Assert.Equal(new Grid(4, 6), reloaded.Get(_creds["grid"].id)!.Grid);
        using var again = await ConnectAsync("grid");
        Assert.Equal(new Grid(4, 6), again.Layout!.Grid);
    }

    [Fact]
    public async Task Info_endpoint_identifies_the_agent_on_the_deck_port()
    {
        var info = await new HttpClient().GetFromJsonAsync<JsonObject>($"http://127.0.0.1:{_host.Port}/info");
        Assert.Equal(_host.Options.AgentId, info!["agentId"]!.GetValue<string>());
        Assert.Null(info["token"]);
    }

    [Fact]
    public void Qr_payload_has_all_fields()
    {
        var uri = new Uri(_host.Server.CreatePairingOffer().Uri);
        Assert.Equal("kopche", uri.Scheme);
        var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
        Assert.Equal("1", q["v"]);
        Assert.Equal(_host.Options.AgentId, q["a"]);
        Assert.Equal(_host.Port.ToString(), q["p"]);
        Assert.Matches("^[A-Za-z0-9_-]{16,64}$", q["s"]!);
        Assert.NotNull(q["h"]);
    }

    private async Task<List<JsonNode>> GetEventsAsync()
    {
        var http = new HttpClient();
        var arr = await http.GetFromJsonAsync<JsonArray>($"http://127.0.0.1:{_host.TestPort}/test/events");
        return arr!.Select(n => n!).ToList();
    }

    /// <summary>Minimal deck client for tests. Validates every received message against the schemas.</summary>
    private sealed class TestDeck : IDisposable
    {
        public ClientWebSocket Socket { get; } = new();
        public string? DeviceId { get; set; }
        public LayoutMessage? Layout { get; set; }
        public StateSnapshotMessage? Snapshot { get; set; }
        private WebSocketCloseStatus? _closeStatus;

        public Task SendAsync(Message m)
        {
            var json = MessageCodec.Encode(m);
            Schemas.AssertValidMessage(json);
            return SendRawAsync(json);
        }

        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private CancellationTokenSource? _keepAlive;
        private long _lastSeq;

        public async Task SendRawAsync(string json)
        {
            await _sendLock.WaitAsync();
            try { await Socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None); }
            finally { _sendLock.Release(); }
        }

        /// <summary>Pings like a real deck (the test heartbeat is 500 ms), for tests that run longer than that. Pongs are then skipped.</summary>
        public void KeepAlive()
        {
            _keepAlive = new CancellationTokenSource();
            var ct = _keepAlive.Token;
            _ = Task.Run(async () =>
            {
                var n = 0;
                while (!ct.IsCancellationRequested && Socket.State == WebSocketState.Open)
                {
                    try { await SendAsync(new PingMessage($"ka-{++n}", 1, Interlocked.Read(ref _lastSeq))); await Task.Delay(200, ct); }
                    catch { return; }
                }
            });
        }

        /// <summary>Receives (schema-validated) messages until <paramref name="last"/> matches; returns all of them in order.</summary>
        public async Task<List<Message>> ReceiveUntilAsync(Func<Message, bool> last)
        {
            var list = new List<Message>();
            while (true)
            {
                var m = await ReceiveAsync<Message>();
                if (_keepAlive != null && m is PongMessage) continue;
                list.Add(m);
                if (last(m)) return list;
            }
        }

        public async Task<T> ReceiveAsync<T>(TimeSpan? timeout = null) where T : Message
        {
            var json = await ReceiveRawAsync(timeout ?? TimeSpan.FromSeconds(3))
                ?? throw new Xunit.Sdk.XunitException($"socket closed ({_closeStatus}) while waiting for {typeof(T).Name}");
            Schemas.AssertValidMessage(json);
            var msg = MessageCodec.Decode(json);
            if (msg is StateUpdateMessage su) Interlocked.Exchange(ref _lastSeq, su.Seq);
            else if (msg is StateSnapshotMessage ss) Interlocked.Exchange(ref _lastSeq, ss.Seq);
            return msg as T ?? throw new Xunit.Sdk.XunitException($"expected {typeof(T).Name}, got {json}");
        }

        public async Task<WebSocketCloseStatus?> ReceiveCloseAsync()
        {
            while (await ReceiveRawAsync(TimeSpan.FromSeconds(3)) != null) { }
            return _closeStatus;
        }

        private async Task<string?> ReceiveRawAsync(TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            var buffer = new byte[64 * 1024];
            using var ms = new MemoryStream();
            WebSocketReceiveResult r;
            do
            {
                r = await Socket.ReceiveAsync(buffer, cts.Token);
                if (r.MessageType == WebSocketMessageType.Close) { _closeStatus = r.CloseStatus; return null; }
                ms.Write(buffer, 0, r.Count);
            } while (!r.EndOfMessage);
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        public void Dispose() { _keepAlive?.Cancel(); Socket.Dispose(); }
    }
}
