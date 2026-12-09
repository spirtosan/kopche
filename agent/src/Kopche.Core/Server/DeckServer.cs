using Kopche.Core.Platform;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Kopche.Core.Config;
using Kopche.Core.Devices;
using Kopche.Core.Layout;
using Kopche.Core.Protocol;
using Kopche.Core.Actions;
using Kopche.Core.State;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Server;

/// <summary>Per-session view of a device: its grid/orientation (persisted in devices.json) and current locale.</summary>
public sealed record DeviceRecord(string DeviceId, string Name, Grid Grid, string Orientation, string? Locale,
    IReadOnlyList<string>? ProfilesShown = null, bool AutoProfile = false, bool? AutoProfileBack = null);

/// <summary>
/// Owns all deck sessions: pairing, authentication, layout per device, state broadcast, press handling.
/// Transport-agnostic: <see cref="RunSessionAsync"/> takes any accepted WebSocket.
/// </summary>
public sealed class DeckServer
{
    public static readonly string AgentVersion =
        typeof(DeckServer).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    private readonly AgentOptions _options;
    private readonly ILogger _log;
    private readonly ConcurrentDictionary<string, DeckSession> _sessions = new();
    private readonly ConcurrentDictionary<string, DeviceRecord> _devices = new();
    private LayoutConfig _layout;
    private int _layoutRev = 1;

    public StateStore State { get; }
    public EventLog Events { get; }
    public KeyLooks Looks { get; }
    public RecipeRunner Runner { get; }
    public DeviceRegistry Registry { get; }
    public PairingService Pairing { get; }
    public string AgentId => _options.AgentId;
    public AgentOptions Options => _options;

    public event Action? SessionsChanged;

    public DeckServer(AgentOptions options, LayoutConfig layout, DeviceRegistry registry, PairingService pairing,
        StateStore state, EventLog events, KeyLooks looks, RecipeRunner runner, ILogger<DeckServer> log,
        IEnumerable<IAgentStatusPart>? statusParts = null, IForegroundWatcher? foreground = null, Editor.EditorService? editor = null,
        DeckBatteries? batteries = null, Chat.ChatHub? chat = null)
    {
        Editor = editor;
        Chat = chat;
        Batteries = batteries ?? new DeckBatteries();
        _foreground = foreground;
        _statusParts = statusParts?.ToList() ?? [];
        foreach (var part in _statusParts) part.Changed += OnStatusPartChanged;
        _lastObs = ObsStatusValue;
        _options = options;
        State = state;
        Events = events;
        Looks = looks;
        Runner = runner;
        _layout = layout;
        _log = log;
        Registry = registry;
        Pairing = pairing;
        State.EnsureKeys(layout.Keys.Keys);
        State.Changed += update =>
        {
            Events.Add("state-changed", new JsonObject { ["seq"] = update.Seq, ["update"] = JsonNode.Parse(MessageCodec.Encode(update)) });
            foreach (var s in _sessions.Values) s.EnqueueStateUpdate(update);
        };
        Runner.UseLayout(layout);
        Runner.Navigate += OnNavigate;
        Looks.Load(layout);
        if (_foreground != null) _foreground.Changed += OnForeground;
        if (Chat != null)
        {
            Chat.SetTabPresent(HasChatTab(layout));
            // Only decks with a chat tab care (a layout without one gets no chat messages at all).
            Chat.Updated += m => { if (HasChatTab(_layout)) foreach (var s in _sessions.Values.Where(x => x.Authenticated)) s.Send(m); };
        }
    }

    /// <summary>M27: the chat tab's source (null in hosts without one).</summary>
    public Chat.ChatHub? Chat { get; }

    /// <summary>M27: what a deck gets after its layout: the chat tab's status and last lines (null = no chat tab).</summary>
    internal ChatMessage? ChatForDeck() => Chat != null && HasChatTab(_layout) ? Chat.Snapshot() : null;

    /// <summary>M27: a profile with kind "chat" exists (only then does the PC read the chat).</summary>
    public static bool HasChatTab(LayoutConfig layout) =>
        layout.Profiles.OfType<JsonObject>().Any(p => p["kind"]?.GetValue<string>() == "chat");

    public IReadOnlyCollection<DeckSession> Sessions => _sessions.Values.ToList();
    /// <summary>The phones connected and logged in now. Right when <see cref="SessionsChanged"/> fires for a new phone,
    /// its session is not marked as logged in yet, so count these, not <c>Sessions.Where(s => s.Authenticated)</c>.</summary>
    public IReadOnlyCollection<string> ConnectedDeviceIds => _sessions.Keys.ToList();
    /// <summary>Battery of each connected deck (device-status).</summary>
    public DeckBatteries Batteries { get; }

    public LayoutConfig Layout => _layout;
    /// <summary>Goes up by one on every layout reload.</summary>
    public int LayoutRev => _layoutRev;

    /// <summary>The grid a deck uses: from its last connection this run, else the one saved in devices.json.</summary>
    public Grid? GridOf(string deviceId) =>
        _devices.TryGetValue(deviceId, out var d) ? d.Grid : Registry.All.FirstOrDefault(x => x.DeviceId == deviceId)?.Grid;

    /// <summary>Agent is quitting: tell every deck now (close 1001) instead of letting them time out.</summary>
    public void CloseAll(string reason = "agent shutting down")
    {
        foreach (var s in _sessions.Values) s.Close(WebSocketCloseStatus.EndpointUnavailable, reason);
    }

    /// <summary>Hot reload: replace the layout and push it to all decks.</summary>
    public void ReplaceLayout(LayoutConfig layout)
    {
        _layout = layout;
        Interlocked.Increment(ref _layoutRev);
        State.EnsureKeys(layout.Keys.Keys);
        Runner.UseLayout(layout);
        Looks.Load(layout);
        Chat?.SetTabPresent(HasChatTab(layout));
        foreach (var s in _sessions.Values) s.SendLayoutAndSnapshot();
        _log.LogInformation("Layout reloaded (rev {Rev})", _layoutRev);
    }

    /// <summary>Tells every connected deck something in its own language (e.g. "Settings were restored").</summary>
    public void Notice(string code, (string en, string bg, string ru) text)
    {
        foreach (var session in _sessions.Values.Where(x => x.Authenticated))
        {
            var locale = _devices.TryGetValue(session.DeviceId!, out var d) ? d.Locale : null;
            session.Send(new NoticeMessage(code, Lang.Pick(locale, text)));
        }
        Events.Add("notice", new JsonObject { ["code"] = code });
    }

    /// <summary>Creates a fresh pairing QR payload (invalidates the previous one).</summary>
    public PairingOffer CreatePairingOffer() =>
        Pairing.CreateOffer(AgentId, _options.AgentName, Network.NetworkInfo.LanAddresses(), _options.Port);

    /// <summary>Removes a paired device: its token stops working and a connected deck is told at once.</summary>
    public bool Revoke(string deviceId)
    {
        var removed = Registry.Remove(deviceId);
        _devices.TryRemove(deviceId, out _);
        if (_sessions.TryGetValue(deviceId, out var s))
        {
            s.Send(new AuthErrorMessage("revoked", "This device was removed on the PC. Pair it again."));
            s.Close((WebSocketCloseStatus)4401, "revoked");
        }
        if (removed)
        {
            Events.Add("device-revoked", new JsonObject { ["deviceId"] = deviceId });
            _log.LogInformation("Device {Device} revoked", deviceId);
        }
        return removed;
    }

    public Task RunSessionAsync(WebSocket socket, string remote, CancellationToken ct)
    {
        var session = new DeckSession(this, socket, remote, _log);
        return session.RunAsync(ct);
    }

    // ---------- called by sessions ----------

    internal Message HandlePairRequest(PairRequestMessage req)
    {
        if (req.Protocol != ProtocolInfo.Version)
            return new AuthErrorMessage("unsupported-protocol", $"Agent speaks protocol {ProtocolInfo.Version}");
        switch (Pairing.TryConsume(req.PairingSecret))
        {
            case PairingService.Result.Invalid:
                Events.Add("pair-failed", new JsonObject { ["reason"] = "invalid" });
                return new AuthErrorMessage("pairing-invalid", "This pairing code is not valid. Show a new QR code on the PC.");
            case PairingService.Result.Expired:
                Events.Add("pair-failed", new JsonObject { ["reason"] = "expired" });
                return new AuthErrorMessage("pairing-expired", "This pairing code expired. Show a new QR code on the PC.");
        }
        var name = string.IsNullOrWhiteSpace(req.SuggestedName) ? req.Device.Model : req.SuggestedName;
        var (device, token) = Registry.Add(name, $"{req.Device.Manufacturer} {req.Device.Model}".Trim());
        Events.Add("device-paired", new JsonObject { ["deviceId"] = device.DeviceId, ["name"] = device.Name, ["model"] = device.Model });
        _log.LogInformation("Paired new device {Device} ({Name})", device.DeviceId, device.Name);
        return new PairOkMessage(device.DeviceId, token, device.Name);
    }

    internal Message Authenticate(DeckSession session, AuthMessage auth)
    {
        if (auth.Protocol != ProtocolInfo.Version)
            return new AuthErrorMessage("unsupported-protocol", $"Agent speaks protocol {ProtocolInfo.Version}");
        switch (Registry.Verify(auth.DeviceId, auth.Token))
        {
            case DeviceRegistry.Check.Unknown:
                return new AuthErrorMessage("unknown-device", "This PC does not know this device. Pair it again.");
            case DeviceRegistry.Check.Revoked:
                return new AuthErrorMessage("revoked", "This device was removed on the PC. Pair it again.");
            case DeviceRegistry.Check.BadToken:
                return new AuthErrorMessage("bad-token", "Wrong device token. Pair it again.");
        }
        var paired = Registry.Get(auth.DeviceId)!;
        Registry.Touch(auth.DeviceId);
        var orientation = paired.Orientation ?? "auto";
        var grid = FitOrientation(paired.Grid ?? DefaultGrid(auth.Screen), orientation == "auto" ? auth.Screen.Orientation : orientation);
        var record = new DeviceRecord(auth.DeviceId, paired.Name, grid, orientation, auth.Locale, paired.ProfilesShown, paired.AutoProfile ?? false, paired.AutoProfileBack);
        _devices[auth.DeviceId] = record;

        // Stale-socket rule: a newer session of the same device replaces the old one.
        if (_sessions.TryGetValue(auth.DeviceId, out var old) && old != session)
            old.Close((WebSocketCloseStatus)4409, "replaced");
        _sessions[auth.DeviceId] = session;
        SessionsChanged?.Invoke();

        Events.Add("session-authenticated", new JsonObject
        {
            ["deviceId"] = auth.DeviceId, ["model"] = auth.Device.Model, ["transport"] = auth.Transport, ["remote"] = session.Remote,
        });
        return new AuthOkMessage(record.Name, session.SessionId, new Heartbeat(_options.HeartbeatIntervalMs, _options.HeartbeatTimeoutMs), _options.DryRun);
    }

    internal void SessionEnded(DeckSession session)
    {
        if (session.DeviceId != null && _sessions.TryGetValue(session.DeviceId, out var current) && current == session)
        {
            _sessions.TryRemove(session.DeviceId, out _);
            Batteries.Forget(session.DeviceId);
            Events.Add("session-ended", new JsonObject { ["deviceId"] = session.DeviceId });
            SessionsChanged?.Invoke();
        }
    }

    internal LayoutMessage BuildLayout(string deviceId)
    {
        var d = _devices[deviceId];
        var layout = LayoutBuilder.Build(_layout, d.Grid, d.Orientation, d.Locale, _layoutRev, deviceId, d.ProfilesShown);
        // A deck that opens while a listed app is in front starts on that app's profile.
        if (d.AutoProfile && AutoProfileFor(_foreground?.Current) is { } auto && layout.Profiles.FirstOrDefault(p => p.Id == auto.Id) is { } ap)
            layout = layout with { Active = new ActiveLocation(ap.Id, ap.Pages[0].Id) };
        Events.Add("layout-sent", new JsonObject
        {
            ["deviceId"] = deviceId, ["rev"] = layout.Rev,
            ["grid"] = $"{layout.Grid.Cols}x{layout.Grid.Rows}",
            ["keys"] = layout.Profiles.Sum(p => p.Pages.Sum(pg => pg.Keys.Count)),
        });
        return layout;
    }

    private readonly List<IAgentStatusPart> _statusParts;
    private string? _lastObs;

    private string ObsStatusValue => _statusParts.FirstOrDefault(p => p.Name == "obs")?.Value ?? "disabled";

    /// <summary>OBS connected/closed: decks get a fresh snapshot so their agent status is current.</summary>
    private void OnStatusPartChanged()
    {
        var now = ObsStatusValue;
        if (Interlocked.Exchange(ref _lastObs, now) == now) return;
        Events.Add("agent-status", new JsonObject { ["obs"] = now });
        foreach (var s in _sessions.Values) s.SendSnapshot();
    }

    /// <summary>A recipe step moves decks (profile.switch, page.switch, folder.open).</summary>
    private void OnNavigate(NavigateRequest r)
    {
        foreach (var s in _sessions.Values)
            if (s.DeviceId != null && (r.Devices == null || r.Devices.Contains(s.DeviceId)))
                s.Send(r.Message);
    }

    /// <summary>Per device: <c>profileAuto</c> is that deck's own "follow the app in front" switch.</summary>
    internal StateSnapshotMessage BuildSnapshot(string? deviceId = null) =>
        State.Snapshot(new AgentStatus(DryRun: _options.DryRun, Obs: ObsStatusValue,
            ProfileAuto: deviceId != null && _devices.TryGetValue(deviceId, out var d) ? d.AutoProfile : null,
            ProfileAutoBack: deviceId != null && _devices.TryGetValue(deviceId, out var d2) ? GoesBack(d2) : null));

    internal void ApplyDeviceSettings(string deviceId, DeviceSettingsMessage m)
    {
        var d = _devices.AddOrUpdate(deviceId,
            _ => throw new InvalidOperationException("device not authenticated"),
            (_, d) => d with { Grid = m.Grid ?? d.Grid, Orientation = m.Orientation ?? d.Orientation, ProfilesShown = m.ProfilesShown ?? d.ProfilesShown, AutoProfile = m.AutoProfile ?? d.AutoProfile, AutoProfileBack = m.AutoProfileBack ?? d.AutoProfileBack });
        if (d.Orientation != "auto") _devices[deviceId] = d = d with { Grid = FitOrientation(d.Grid, d.Orientation) };
        if (Registry.Get(deviceId) is { } paired)
            Registry.Update(paired with { Grid = d.Grid, Orientation = d.Orientation, ProfilesShown = d.ProfilesShown, AutoProfile = d.AutoProfile, AutoProfileBack = d.AutoProfileBack });
        Events.Add("device-settings", new JsonObject
        {
            ["deviceId"] = deviceId, ["grid"] = $"{d.Grid.Cols}x{d.Grid.Rows}", ["orientation"] = d.Orientation,
            ["profilesShown"] = d.ProfilesShown is { } ps ? string.Join(",", ps) : null, ["autoProfile"] = d.AutoProfile, ["autoProfileBack"] = d.AutoProfileBack,
        });
    }

    /// <summary>
    /// Handles a press: <c>pending</c> goes out at once (the ack), then the run reports its own progress.
    /// Returns the run so tests can await it.
    /// </summary>
    /// <summary>The deck's editor (M7); null in hosts without one.</summary>
    public Editor.EditorService? Editor { get; }

    internal async Task HandleEditor(string deviceId, EditorMessage m, Action<Message> send)
    {
        if (Editor == null) { send(new EditorResultMessage(m.Id, false, Error: new EditorError("edit.unavailable", "No editor on this PC"))); return; }
        var locale = _devices.TryGetValue(deviceId, out var d) ? d.Locale : null;
        var result = await Editor.HandleAsync(m, _layout, locale);
        Events.Add("editor", new JsonObject { ["deviceId"] = deviceId, ["op"] = m.Op, ["ok"] = result.Ok, ["keyId"] = result.Data?["keyId"]?.DeepClone(), ["error"] = result.Error?.Code });
        send(result);
    }

    internal Task HandlePress(string deviceId, PressMessage press, Action<ActionStatusMessage> send)
    {
        Events.Add("press-received", new JsonObject
        {
            ["deviceId"] = deviceId, ["pressId"] = press.Id, ["keyId"] = press.KeyId,
            ["kind"] = press.Kind, ["profileId"] = press.ProfileId, ["pageId"] = press.PageId,
        });
        _log.LogInformation("Press {Key} ({Kind}) from {Device}", press.KeyId, press.Kind, deviceId);

        send(new ActionStatusMessage(press.Id, press.KeyId, "pending"));

        if (!_layout.Keys.TryGetValue(press.KeyId, out var key))
        {
            send(new ActionStatusMessage(press.Id, press.KeyId, "error",
                Error: new ActionError("params.invalid", $"Unknown key '{press.KeyId}'")));
            return Task.CompletedTask;
        }
        var locale = _devices.TryGetValue(deviceId, out var d) ? d.Locale : null;
        return Runner.StartAsync(deviceId, locale, press, key, send);
    }

    internal void Emit(string kind, JsonObject data) => Events.Add(kind, data);

    /// <summary>
    /// First-connect grid from the screen size: phones 5×3, small tablets (≥ 600 dp short side) 6×4, big tablets
    /// (≥ 720 dp) 7×5 — landscape numbers, swapped for portrait.
    /// </summary>
    internal static Grid DefaultGrid(ScreenInfo s)
    {
        var shortDp = Math.Min(s.WidthPx, s.HeightPx) * 160.0 / Math.Max(s.DensityDpi, 1);
        var g = shortDp >= 720 ? new Grid(7, 5) : shortDp >= 600 ? new Grid(6, 4) : new Grid(5, 3);
        return FitOrientation(g, s.Orientation);
    }

    /// <summary>Landscape wants more columns than rows, portrait the other way round; a square grid fits both.</summary>
    internal static Grid FitOrientation(Grid g, string orientation) =>
        (orientation == "landscape" && g.Cols < g.Rows) || (orientation == "portrait" && g.Cols > g.Rows) ? new Grid(g.Rows, g.Cols) : g;

    // ---------- auto profile (docs/recipes.md §1.2) ----------

    private readonly IForegroundWatcher? _foreground;
    private string? _lastAutoProfile; // set by the last switch; used for "revert"

    /// <summary>The profile whose autoSwitch.processes lists <paramref name="exe"/> (with or without ".exe", any case).</summary>
    internal (string Id, bool Revert)? AutoProfileFor(string? exe)
    {
        if (string.IsNullOrEmpty(exe)) return null;
        static string Norm(string s) => s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s;
        var name = Norm(exe);
        foreach (var node in _layout.Profiles)
            if (node is JsonObject p && p["autoSwitch"] is JsonObject auto && auto["processes"] is JsonArray procs
                && procs.Any(x => x?.GetValue<string>() is { } s && string.Equals(Norm(s), name, StringComparison.OrdinalIgnoreCase)))
                return (p["id"]!.GetValue<string>(), auto["revert"]?.GetValue<bool>() == true);
        return null;
    }

    private bool ProfileReverts(string profileId) =>
        _layout.Profiles.OfType<JsonObject>().FirstOrDefault(p => p["id"]?.GetValue<string>() == profileId)
            ?["autoSwitch"]?["revert"]?.GetValue<bool>() == true;

    /// <summary>What this deck does when the app leaves the front, as shown in its settings: its own choice, else
    /// whether any auto profile in the layout says "revert".</summary>
    private bool GoesBack(DeviceRecord d) => d.AutoProfileBack ??
        _layout.Profiles.OfType<JsonObject>().Any(p => p["autoSwitch"]?["revert"]?.GetValue<bool>() == true);

    /// <summary>The first tab of a device (its "home"), where "revert" goes back to.</summary>
    private string HomeProfile(DeviceRecord d)
    {
        var ids = _layout.Profiles.OfType<JsonObject>().Select(p => p["id"]!.GetValue<string>()).ToList();
        return d.ProfilesShown?.FirstOrDefault(ids.Contains) ?? ids[0];
    }

    /// <summary>
    /// A different program came to the front: decks that follow apps go to its profile. Only changes act, so a tab
    /// chosen by hand stays until the next change. Leaving the app does nothing unless its profile says "revert".
    /// </summary>
    private void OnForeground()
    {
        var exe = _foreground!.Current;
        var target = AutoProfileFor(exe);
        string? revertFrom = null;
        var profileRevert = false;
        if (target == null)
        {
            if (_lastAutoProfile == null) return;
            profileRevert = ProfileReverts(_lastAutoProfile);
            revertFrom = _lastAutoProfile;
            _lastAutoProfile = null;
        }
        else _lastAutoProfile = target.Value.Id;

        var sent = new JsonArray();
        foreach (var s in _sessions.Values)
        {
            if (s.DeviceId == null || !_devices.TryGetValue(s.DeviceId, out var d) || !d.AutoProfile) continue;
            if (target == null && !(d.AutoProfileBack ?? profileRevert)) continue; // this deck stays where it is
            var profileId = target?.Id ?? HomeProfile(d);
            s.Send(new NavigateMessage(profileId, Reason: "auto-profile"));
            sent.Add(s.DeviceId);
        }
        Events.Add("auto-profile", new JsonObject
        {
            ["process"] = exe, ["profileId"] = target?.Id, ["revertFrom"] = revertFrom, ["devices"] = sent,
        });
        _log.LogInformation("Auto profile: {Process} -> {Profile} ({Count} deck(s))", exe, target?.Id ?? "home", sent.Count);
    }
}
