namespace Kopche.Core.Platform;

// OS seams (docs/architecture.md §3.2). Kopche.Core and the built-in plugins only see these interfaces;
// Kopche.Platform.Windows implements them. Every service raises its events OUTSIDE its own locks, because
// handlers re-read state (KeyLooks) and may call back into the service.

/// <summary>An expected failure with a stable error code (docs/plugins.md §4), e.g. "audio.device-not-found".</summary>
public sealed class ActionException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

// ---------- audio ----------

public enum AudioFlow { Output, Input }

public sealed record AudioDevice(string Id, string Name, AudioFlow Flow, bool IsDefault);

/// <summary>Mute/volume of one endpoint. Volume is 0–100.</summary>
public sealed record EndpointState(string Name, bool Muted, int Volume);

/// <summary>
/// One app's audio, all sessions of the same process name merged: muted only when every
/// session is muted. <see cref="App"/> is the lower-case process name with ".exe" ("spotify.exe"),
/// or "system sounds".
/// </summary>
public sealed record AudioApp(string App, bool Muted, int Volume, string? ExePath, string? DisplayName);

public interface IAudioService : IDisposable
{
    /// <summary>Anything changed: endpoint mute/volume, default device, device plugged/unplugged, sessions.</summary>
    event Action? Changed;

    /// <summary>A new app started playing sound (first session of that app). Sticky group mute hooks in here.</summary>
    event Action<AudioApp>? AppAppeared;

    IReadOnlyList<AudioDevice> Devices();

    /// <summary>
    /// <paramref name="device"/>: "mic" (default input), "speakers" (default output), or a device name
    /// (exact, else case-insensitive part of the name). Null = no such device right now (state "unavailable").
    /// </summary>
    EndpointState? GetEndpoint(string device);

    /// <summary>Throws <see cref="ActionException"/> (audio.no-device / audio.device-not-found).</summary>
    void SetMute(string device, bool muted);

    void SetVolume(string device, int volume);

    void SetDefault(string device, AudioFlow flow);

    string? DefaultName(AudioFlow flow);

    IReadOnlyList<AudioApp> Apps();

    /// <summary>Mutes/unmutes all sessions of an app. Returns false if the app has no audio session.</summary>
    bool SetAppMute(string app, bool muted);

    bool SetAppVolume(string app, int volume);
}

/// <summary>
/// Named app groups (audio-groups.json, e.g. "games") as other plugins see them: the OBS "Talk" key mutes a group in
/// Windows. Implemented by the built-in AudioGroups.
/// </summary>
public interface IAudioGroups
{
    /// <summary>Muted (sticky, or every playing app muted); null = no such group.</summary>
    bool? IsMuted(string group);

    /// <summary>value null = toggle. Sticky: programs of the group that start later are muted too. Returns the new mute.</summary>
    bool SetGroupMute(string group, bool? value, bool sticky);

    /// <summary>A Kopche-side group mode changed (sticky on / off, the groups file reloaded).</summary>
    event Action? Changed;

    /// <summary>M32: is this program ("x.exe") in the group? Null = no such group.</summary>
    bool? HasApp(string group, string app);
}

// ---------- media ----------

/// <summary><paramref name="ArtHash"/>: sha256 of the album art the app reports (null = none); its bytes come from <see cref="IMediaService.Art"/>.</summary>
public sealed record NowPlaying(bool Playing, string? Title, string? Artist, string? App, string? ArtHash = null);

public enum MediaCommand { PlayPause, Next, Previous, Stop }

public interface IMediaService : IDisposable
{
    event Action? Changed;
    /// <summary>Null when no app reports a media session.</summary>
    NowPlaying? Current { get; }
    Task SendAsync(MediaCommand command, CancellationToken ct);
    /// <summary>PNG/JPEG bytes of a current album art (see <see cref="NowPlaying.ArtHash"/>); null when not known.</summary>
    byte[]? Art(string hash) => null;
}

// ---------- processes / system ----------

public enum WindowMode { Normal, Minimized, Hidden }

public sealed record LaunchRequest(string Path, string? Args, string? WorkDir, WindowMode Window, bool NoFocus, bool IfNotRunning);

public enum LaunchOutcome { Started, AlreadyRunning }

public interface IProcessService : IDisposable
{
    /// <summary>A watched app started or exited.</summary>
    event Action? Changed;

    /// <summary>Is a process with this name ("x.exe" or "x") running? Starts watching that name.</summary>
    bool IsRunning(string app);

    /// <summary>Throws <see cref="ActionException"/> app.not-found / app.launch-failed.</summary>
    Task<LaunchOutcome> LaunchAsync(LaunchRequest request, CancellationToken ct);

    /// <summary>Closes all processes with this name: WM_CLOSE first, kill after <paramref name="timeoutMs"/> if <paramref name="kill"/>.
    /// Returns how many were running. Throws app.close-failed if they are still running.</summary>
    Task<int> CloseAsync(string app, bool kill, int timeoutMs, CancellationToken ct);
}

public interface ISystemService
{
    void Lock();
    void OpenUrl(string url, string? browser);
    void OpenFile(string path);

    /// <summary>Runs a command line. <paramref name="shell"/>: cmd / powershell / none (program + args). Returns the exit
    /// code when <paramref name="wait"/>, else null. Throws app.not-found / app.launch-failed.</summary>
    Task<int?> RunAsync(string command, string shell, bool hidden, bool wait, CancellationToken ct);

    /// <summary>sleep / shutdown / restart (immediately; the plugin does any delay so it can be cancelled).</summary>
    void Power(string action);

    /// <summary>snip: open the screen-snip tool. file: save the screen as PNG in <paramref name="folder"/>, returns the path.</summary>
    string? Screenshot(string mode, string? folder);
}

/// <summary>The program in front on the PC (e.g. "FortniteClient-Win64-Shipping.exe"), for auto profile switching.</summary>
public interface IForegroundWatcher
{
    /// <summary>File name of the foreground process, or null (desktop, lock screen, unknown).</summary>
    string? Current { get; }
    event Action? Changed;
}

/// <summary>
/// M32: keys Kopche holds down for a game (push-to-talk) until it lets go. Key names as in "Press keys", one key only
/// ("Pause", "F7"); no Ctrl / Shift / Alt / Win (holding those would change every other key the person presses).
/// </summary>
public interface IHeldKeys
{
    /// <summary>Throws <see cref="ActionException"/> params.invalid when <paramref name="key"/> is not one plain key.</summary>
    void Check(string key);

    /// <summary>Presses the key (stays down until <see cref="Up"/>). Throws when Windows blocks it.</summary>
    void Down(string key);
    void Up(string key);

    /// <summary>The person let go of a key Kopche holds, on the real keyboard (the game then saw it go up). The same
    /// name as given to <see cref="Down"/>. Raised on a pool thread.</summary>
    event Action<string>? ReleasedByHand;
}

/// <summary>M32: Talk pauses "Game push-to-talk" (the party stops hearing you) and resumes it after.</summary>
public interface IGamePushToTalk
{
    /// <summary>A reason to let go of every game push-to-talk key ("talk"); all reasons gone = held again.</summary>
    void SetPaused(string reason, bool paused);
}

/// <summary>Input that goes to the focused window (keys, typing) and the clipboard.</summary>
public interface IInputService
{
    /// <summary>"ctrl+shift+m", "f13", "win+shift+s"; throws params.invalid for unknown key names.</summary>
    Task SendKeysAsync(string combo, int holdMs, CancellationToken ct);
    Task TypeTextAsync(string text, int delayMs, CancellationToken ct);
    void SetClipboard(string text);
}

/// <summary>
/// Windows' own camera switch for this user (Settings → Privacy → Camera → "Let apps access your camera"). Off = no
/// program gets the camera (the light stays off), OBS too. Read from Windows (truth rule).
/// </summary>
public interface ICameraPrivacy
{
    /// <summary>True = apps may use the camera; false = off for this user or for the whole PC; null = this PC can't tell.</summary>
    bool? Allowed { get; }

    /// <summary>The PC-wide switch ("Camera access") is off: only Settings can turn it back on (it may need an admin).</summary>
    bool BlockedForPc { get; }

    /// <summary>Raised when the switch changed (by Kopche or by hand in Settings).</summary>
    event Action? Changed;

    /// <summary>Flips the switch. Throws <see cref="ActionException"/> system.camera-pc-off / system.camera-failed.</summary>
    Task SetAsync(bool allow, CancellationToken ct);
}

/// <summary>Stand-ins used when no platform is wired (tests, a future headless/Linux build): everything is unavailable.</summary>
/// <summary>PC load and temperatures for tiles (M11). Null = this PC cannot tell (no NVIDIA card, no sensor access).</summary>
public sealed record PcStats(double? Cpu, double? Ram, double? Gpu, double? GpuTemp, double? CpuTemp = null);

/// <summary>
/// CPU temperature needs an elevated helper (Windows: Kopche.Sensors, set up once with a UAC prompt). <see cref="Offer"/>
/// starts that setup when the helper is missing: once per run, and never again after the user said no, unless
/// <paramref name="askAgain"/> (tray menu).
/// </summary>
public interface ISensorSetup
{
    void Offer(bool askAgain);
}

public interface ISystemStats
{
    /// <summary>Reads the current values; CPU load is the average since the previous call. Cheap: call every few seconds.</summary>
    PcStats Read();
}

public static class NullPlatform
{
    public sealed class Audio : IAudioService
    {
        public event Action? Changed { add { } remove { } }
        public event Action<AudioApp>? AppAppeared { add { } remove { } }
        public IReadOnlyList<AudioDevice> Devices() => [];
        public EndpointState? GetEndpoint(string device) => null;
        public void SetMute(string device, bool muted) => throw new ActionException("audio.no-device", "No audio support on this PC");
        public void SetVolume(string device, int volume) => throw new ActionException("audio.no-device", "No audio support on this PC");
        public void SetDefault(string device, AudioFlow flow) => throw new ActionException("audio.no-device", "No audio support on this PC");
        public string? DefaultName(AudioFlow flow) => null;
        public IReadOnlyList<AudioApp> Apps() => [];
        public bool SetAppMute(string app, bool muted) => false;
        public bool SetAppVolume(string app, int volume) => false;
        public void Dispose() { }
    }

    public sealed class Media : IMediaService
    {
        public event Action? Changed { add { } remove { } }
        public NowPlaying? Current => null;
        public Task SendAsync(MediaCommand command, CancellationToken ct) => throw new ActionException("media.unavailable", "No media support on this PC");
        public void Dispose() { }
    }

    public sealed class Processes : IProcessService
    {
        public event Action? Changed { add { } remove { } }
        public bool IsRunning(string app) => false;
        public Task<LaunchOutcome> LaunchAsync(LaunchRequest request, CancellationToken ct) => throw new ActionException("app.launch-failed", "No process support on this PC");
        public Task<int> CloseAsync(string app, bool kill, int timeoutMs, CancellationToken ct) => Task.FromResult(0);
        public void Dispose() { }
    }

    public sealed class SystemActions : ISystemService
    {
        public void Lock() => throw new ActionException("system.unsupported", "Not supported on this PC");
        public void OpenUrl(string url, string? browser) => throw new ActionException("system.unsupported", "Not supported on this PC");
        public void OpenFile(string path) => throw new ActionException("system.unsupported", "Not supported on this PC");
        public Task<int?> RunAsync(string command, string shell, bool hidden, bool wait, CancellationToken ct) => throw new ActionException("system.unsupported", "Not supported on this PC");
        public void Power(string action) => throw new ActionException("system.unsupported", "Not supported on this PC");
        public string? Screenshot(string mode, string? folder) => throw new ActionException("system.unsupported", "Not supported on this PC");
    }

    public sealed class NoCamera : ICameraPrivacy
    {
        public bool? Allowed => null;
        public bool BlockedForPc => false;
        public event Action? Changed { add { } remove { } }
        public Task SetAsync(bool allow, CancellationToken ct) => throw new ActionException("system.unsupported", "Not supported on this PC");
    }

    public sealed class NoSensorSetup : ISensorSetup
    {
        public void Offer(bool askAgain) { }
    }

    public sealed class NoStats : ISystemStats
    {
        public PcStats Read() => new(null, null, null, null);
    }

    public sealed class NoForeground : IForegroundWatcher
    {
        public string? Current => null;
        public event Action? Changed { add { } remove { } }
    }

    public sealed class NoHeldKeys : IHeldKeys
    {
        public void Check(string key) { }
        public void Down(string key) => throw new ActionException("system.unsupported", "Not supported on this PC");
        public void Up(string key) { }
        public event Action<string>? ReleasedByHand { add { } remove { } }
    }

    public sealed class Input : IInputService
    {
        public Task SendKeysAsync(string combo, int holdMs, CancellationToken ct) => throw new ActionException("system.unsupported", "Not supported on this PC");
        public Task TypeTextAsync(string text, int delayMs, CancellationToken ct) => throw new ActionException("system.unsupported", "Not supported on this PC");
        public void SetClipboard(string text) => throw new ActionException("system.unsupported", "Not supported on this PC");
    }
}
