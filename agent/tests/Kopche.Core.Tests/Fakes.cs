using Kopche.Core.Actions;
using Kopche.Core.Platform;

namespace Kopche.Core.Tests;

/// <summary>In-memory audio: endpoints + app sessions, raising the same events as Core Audio.</summary>
public sealed class FakeAudioService : IAudioService
{
    private readonly Lock _gate = new();
    public Dictionary<string, EndpointState> Endpoints { get; } = new()
    {
        ["mic"] = new("Microphone (Fake Headset)", false, 80),
        ["speakers"] = new("Speakers (Fake)", false, 50),
    };
    private readonly Dictionary<string, AudioApp> _apps = new();
    public int SetMuteCalls;

    public event Action? Changed;
    public event Action<AudioApp>? AppAppeared;

    /// <summary>Like a headset button: the mute changes outside Kopche and Windows sends a notification.</summary>
    public void ExternalMute(string device, bool muted)
    {
        lock (_gate) Endpoints[device] = Endpoints[device] with { Muted = muted };
        Changed?.Invoke();
    }

    public void Unplug(string device) { lock (_gate) Endpoints.Remove(device); Changed?.Invoke(); }

    public void StartApp(string app, bool muted = false)
    {
        var a = new AudioApp(app, muted, 100, $"C:\\Apps\\{app}", app);
        lock (_gate) _apps[app] = a;
        AppAppeared?.Invoke(a);
        Changed?.Invoke();
    }

    public AudioApp App(string app) { lock (_gate) return _apps[app]; }

    public IReadOnlyList<AudioDevice> Devices() => [];

    public EndpointState? GetEndpoint(string device) { lock (_gate) return Endpoints.GetValueOrDefault(device); }

    public void SetMute(string device, bool muted)
    {
        lock (_gate)
        {
            if (!Endpoints.TryGetValue(device, out var e)) throw new ActionException("audio.no-device", device);
            Endpoints[device] = e with { Muted = muted };
            SetMuteCalls++;
        }
        Changed?.Invoke();
    }

    public void SetVolume(string device, int volume)
    {
        lock (_gate) Endpoints[device] = Endpoints[device] with { Volume = volume };
        Changed?.Invoke();
    }

    public void SetDefault(string device, AudioFlow flow) { }
    public string? DefaultName(AudioFlow flow) => flow == AudioFlow.Input ? Endpoints.GetValueOrDefault("mic")?.Name : Endpoints.GetValueOrDefault("speakers")?.Name;

    public IReadOnlyList<AudioApp> Apps() { lock (_gate) return _apps.Values.ToList(); }

    public bool SetAppMute(string app, bool muted)
    {
        lock (_gate)
        {
            if (!_apps.TryGetValue(app, out var a)) return false;
            _apps[app] = a with { Muted = muted };
        }
        Changed?.Invoke();
        return true;
    }

    public bool SetAppVolume(string app, int volume)
    {
        lock (_gate)
        {
            if (!_apps.TryGetValue(app, out var a)) return false;
            _apps[app] = a with { Volume = volume };
        }
        Changed?.Invoke();
        return true;
    }

    public void Dispose() { }
}

public sealed class FakeProcessService : IProcessService
{
    public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<LaunchRequest> Launched { get; } = [];
    public event Action? Changed;

    private static string Name(string app) => Path.GetFileNameWithoutExtension(app);

    public bool IsRunning(string app) => Running.Contains(Name(app));

    public Task<LaunchOutcome> LaunchAsync(LaunchRequest request, CancellationToken ct)
    {
        Launched.Add(request);
        if (request.Path.Contains("missing")) throw new ActionException("app.not-found", request.Path);
        Running.Add(request.Path.EndsWith(".ahk") ? "AutoHotkey64" : Name(request.Path)); // scripts run under the AutoHotkey exe
        Changed?.Invoke();
        return Task.FromResult(LaunchOutcome.Started);
    }

    public Task<int> CloseAsync(string app, bool kill, int timeoutMs, CancellationToken ct)
    {
        var n = Running.Remove(Name(app)) ? 1 : 0;
        Changed?.Invoke();
        return Task.FromResult(n);
    }

    public void Dispose() { }
}

public sealed class FakeSystemService : ISystemService
{
    public int Locks;
    public List<string> Urls { get; } = [];
    public void Lock() => Locks++;
    public void OpenUrl(string url, string? browser) => Urls.Add(url);
    public void OpenFile(string path) => throw new ActionException("file.not-found", path);
    public List<string> Runs { get; } = [];
    public List<string> PowerActions { get; } = [];
    public int? RunExitCode { get; set; }
    public Task<int?> RunAsync(string command, string shell, bool hidden, bool wait, CancellationToken ct)
    {
        Runs.Add($"{shell}:{command}");
        return Task.FromResult(wait ? RunExitCode ?? 0 : (int?)null);
    }
    public void Power(string action) => PowerActions.Add(action);
    public string? Screenshot(string mode, string? folder) => mode == "file" ? "C:/Pictures/Screenshots" : null;
}

public sealed class FakeInputService : IInputService
{
    public List<string> Sent { get; } = [];
    public string? Clipboard { get; private set; }
    public Task SendKeysAsync(string combo, int holdMs, CancellationToken ct) { Sent.Add("keys:" + combo); return Task.CompletedTask; }
    public Task TypeTextAsync(string text, int delayMs, CancellationToken ct) { Sent.Add("text:" + text); return Task.CompletedTask; }
    public void SetClipboard(string text) => Clipboard = text;
}

public sealed class FakeForeground : IForegroundWatcher
{
    public string? Current { get; private set; }
    public event Action? Changed;
    public void Set(string? exe) { Current = exe; Changed?.Invoke(); }
}

/// <summary>A fixed "All apps" list (the real one depends on the PC).</summary>
public sealed class FakeApps : IOptionsSource
{
    public string Id => "apps.installed";
    public Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<OptionItem>>(
    [
        new(@"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "Calculator"),
        new(@"shell:AppsFolder\LibreOffice.Calc", "LibreOffice Calc"),
        new(@"shell:AppsFolder\Notepad", "Notepad"),
        new(@"shell:AppsFolder\Notepad++", "Notepad++"),
    ]);
}

/// <summary>M32: keys "held" for a game; <see cref="Log"/> records every down / up in order.</summary>
public sealed class FakeHeldKeys : IHeldKeys
{
    public HashSet<string> Held { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Log { get; } = [];
    public bool Block { get; set; }
    public event Action<string>? ReleasedByHand;
    public void Check(string key)
    {
        if (key.Contains('+') || key.Trim().ToLowerInvariant() is "ctrl" or "shift" or "alt" or "win")
            throw new ActionException("params.invalid", $"'key': \"{key}\" must be one key");
    }
    public void Down(string key)
    {
        if (Block) throw new ActionException("internal", "Windows blocked the key press");
        Held.Add(key); Log.Add("down:" + key);
    }
    public void Up(string key) { Held.Remove(key); Log.Add("up:" + key); }
    /// <summary>The person lets go of the key on the real keyboard (the game saw it go up).</summary>
    public void HandRelease(string key) { Held.Remove(key); Log.Add("hand-up:" + key); ReleasedByHand?.Invoke(key); }
}
