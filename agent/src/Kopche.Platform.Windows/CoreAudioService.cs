using System.Diagnostics;
using System.Runtime.InteropServices;
using Kopche.Core.Config;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Kopche.Platform.Windows;

/// <summary>
/// <see cref="IAudioService"/> on Windows Core Audio, fully event-driven (no polling):
/// endpoint mute/volume notifications (this is what fires when a headset's mute button mutes the mic in Windows),
/// device add/remove/default-change notifications, and per-session notifications for app mute/volume.
/// Create it on an MTA thread (thread pool). COM callbacks only schedule work; events are raised outside locks.
/// </summary>
public sealed class CoreAudioService : IAudioService, IMMNotificationClient
{
    private readonly ILogger _log;
    private readonly AgentOptions _options;
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly Lock _gate = new();
    private List<MMDevice> _devices = [];
    private readonly Dictionary<AudioFlow, string?> _defaultIds = new();
    private readonly List<AudioSessionManager> _managers = [];
    private Dictionary<string, SessionEntry> _sessions = new();
    private HashSet<string> _knownApps = [];
    private int _rebuildQueued, _sessionsQueued;
    private bool _disposed;

    public event Action? Changed;
    public event Action<AudioApp>? AppAppeared;

    public CoreAudioService(AgentOptions options, ILogger<CoreAudioService> log)
    {
        _log = log;
        _options = options;
        RebuildDevices();
        RebuildSessions(raiseNew: false);
        _enumerator.RegisterEndpointNotificationCallback(this);
    }

    // ---------- endpoints ----------

    public IReadOnlyList<AudioDevice> Devices()
    {
        lock (_gate)
            return _devices.Select(d => Safe(() => new AudioDevice(Id(d), Name(d), Flow(d),
                Id(d) == _defaultIds.GetValueOrDefault(Flow(d))), null)).OfType<AudioDevice>().ToList();
    }

    /// <summary>For a device group (settings audio.speakers): muted only when every device is muted; volume of the first.</summary>
    public EndpointState? GetEndpoint(string device)
    {
        lock (_gate)
        {
            var states = Resolve(device).Select(d => Safe<EndpointState?>(() =>
            {
                var v = d.AudioEndpointVolume;
                return new EndpointState(Name(d), v.Mute, (int)Math.Round(v.MasterVolumeLevelScalar * 100));
            }, null)).OfType<EndpointState>().ToList();
            if (states.Count == 0) return null;
            return new EndpointState(string.Join(" + ", states.Select(s => s.Name)), states.All(s => s.Muted), states[0].Volume);
        }
    }

    public void SetMute(string device, bool muted)
    {
        lock (_gate)
        {
            var list = Resolve(device);
            if (list.Count == 0) throw NotFound(device);
            foreach (var d in list) d.AudioEndpointVolume.Mute = muted;
        }
        _log.LogInformation("{Device} {State}", device, muted ? "muted" : "unmuted");
    }

    public void SetVolume(string device, int volume)
    {
        lock (_gate)
        {
            var list = Resolve(device);
            if (list.Count == 0) throw NotFound(device);
            foreach (var d in list) d.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume, 0, 100) / 100f;
        }
    }

    public void SetDefault(string device, AudioFlow flow)
    {
        string id;
        lock (_gate)
        {
            var d = FindByName(device, flow) ?? throw new ActionException("audio.device-not-found", $"'{device}'");
            id = Id(d);
        }
        PolicyConfig.SetDefault(id);
        _log.LogInformation("Default {Flow} → {Device}", flow, device);
    }

    public string? DefaultName(AudioFlow flow)
    {
        lock (_gate)
        {
            var id = _defaultIds.GetValueOrDefault(flow);
            var d = _devices.FirstOrDefault(x => Id(x) == id);
            return d == null ? null : Safe(() => Name(d), null);
        }
    }

    /// <summary>
    /// "mic"/"speakers": the devices from settings (audio.mic / audio.speakers) if set — e.g. the real outputs behind a
    /// Voicemeeter default device, which ignores Windows mute — else the Windows default. Otherwise one device by name.
    /// </summary>
    private List<MMDevice> Resolve(string device)
    {
        if (device is not ("mic" or "speakers")) return FindByName(device, null) is { } one ? [one] : [];
        var flow = device == "mic" ? AudioFlow.Input : AudioFlow.Output;
        var names = device == "mic" ? _options.MicDevices : _options.SpeakerDevices;
        if (names is { Count: > 0 }) return names.Select(n => FindByName(n, flow)).OfType<MMDevice>().Distinct().ToList();
        var def = _devices.FirstOrDefault(d => Id(d) == _defaultIds.GetValueOrDefault(flow));
        return def == null ? [] : [def];
    }

    /// <summary>Exact friendly name first, then "contains" (outputs before inputs when the flow is not given).</summary>
    private MMDevice? FindByName(string name, AudioFlow? flow)
    {
        var candidates = _devices.Where(d => flow == null || Flow(d) == flow).OrderBy(d => Flow(d) == AudioFlow.Output ? 0 : 1).ToList();
        return candidates.FirstOrDefault(d => string.Equals(Safe(() => Name(d), ""), name, StringComparison.OrdinalIgnoreCase))
            ?? candidates.FirstOrDefault(d => Safe(() => Name(d), "").Contains(name, StringComparison.OrdinalIgnoreCase));
    }

    // Reading a device's name/id from Windows opens its property store: slow (hundreds of ms on some setups).
    // So they are read once per device rebuild and kept here.
    private sealed record DevInfo(string Id, string Name, AudioFlow Flow);
    private Dictionary<MMDevice, DevInfo> _info = new(ReferenceEqualityComparer.Instance);
    private DevInfo Info(MMDevice d) => _info.TryGetValue(d, out var i) ? i : new DevInfo("", "", AudioFlow.Output);
    private string Id(MMDevice d) => Info(d).Id;
    private string Name(MMDevice d) => Info(d).Name;
    private AudioFlow Flow(MMDevice d) => Info(d).Flow;
    private static AudioFlow ReadFlow(MMDevice d) => d.DataFlow == DataFlow.Capture ? AudioFlow.Input : AudioFlow.Output;

    private static ActionException NotFound(string device) =>
        device is "mic" or "speakers" ? new("audio.no-device", device == "mic" ? "no microphone" : "no speakers") : new("audio.device-not-found", $"'{device}'");

    private void RebuildDevices()
    {
        var fresh = new List<MMDevice>();
        var info = new Dictionary<MMDevice, DevInfo>(ReferenceEqualityComparer.Instance);
        foreach (var d in _enumerator.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active))
        {
            try
            {
                info[d] = new DevInfo(d.ID, d.FriendlyName, ReadFlow(d));
                d.AudioEndpointVolume.OnVolumeNotification += _ => RaiseChanged(); // headset button, Windows mixer, other apps
                fresh.Add(d);
            }
            catch (Exception e) { _log.LogDebug("Skipping endpoint: {Msg}", e.Message); d.Dispose(); }
        }
        List<MMDevice> old;
        lock (_gate)
        {
            old = _devices;
            _devices = fresh;
            _info = info;
            _defaultIds[AudioFlow.Output] = DefaultId(DataFlow.Render);
            _defaultIds[AudioFlow.Input] = DefaultId(DataFlow.Capture);
        }
        foreach (var d in old) Safe(() => { d.Dispose(); return 0; }, 0);
        _log.LogInformation("Audio devices: {Count} active; default output {Out}; default input {In}",
            fresh.Count, DefaultName(AudioFlow.Output) ?? "none", DefaultName(AudioFlow.Input) ?? "none");
    }

    private string? DefaultId(DataFlow flow)
    {
        try { return _enumerator.HasDefaultAudioEndpoint(flow, Role.Console) ? _enumerator.GetDefaultAudioEndpoint(flow, Role.Console).ID : null; }
        catch { return null; }
    }

    // ---------- app sessions ----------

    private sealed class SessionEntry(AudioSessionControl control, string app, string? exePath, string? displayName) : IAudioSessionEventsHandler
    {
        public AudioSessionControl Control { get; } = control;
        public string App { get; } = app;
        public string? ExePath { get; } = exePath;
        public string? DisplayName { get; } = displayName;
        public Action? OnVolume, OnGone;

        public void OnVolumeChanged(float volume, bool isMuted) => OnVolume?.Invoke();
        public void OnStateChanged(AudioSessionState state) { if (state == AudioSessionState.AudioSessionStateExpired) OnGone?.Invoke(); }
        public void OnSessionDisconnected(AudioSessionDisconnectReason disconnectReason) => OnGone?.Invoke();
        public void OnDisplayNameChanged(string displayName) { }
        public void OnIconPathChanged(string iconPath) { }
        public void OnChannelVolumeChanged(uint channelCount, IntPtr newVolumes, uint channelIndex) { }
        public void OnGroupingParamChanged(ref Guid groupingId) { }
    }

    public IReadOnlyList<AudioApp> Apps()
    {
        lock (_gate)
        {
            var list = new List<AudioApp>();
            foreach (var g in _sessions.Values.GroupBy(s => s.App))
            {
                var states = g.Select(s => Safe<(bool muted, float vol)?>(() => (s.Control.SimpleAudioVolume.Mute, s.Control.SimpleAudioVolume.Volume), null))
                    .OfType<(bool muted, float vol)>().ToList();
                if (states.Count == 0) continue;
                var first = g.First();
                list.Add(new AudioApp(g.Key, states.All(s => s.muted), (int)Math.Round(states.Max(s => s.vol) * 100), first.ExePath, first.DisplayName));
            }
            return list;
        }
    }

    public bool SetAppMute(string app, bool muted) => ForApp(app, s => s.Control.SimpleAudioVolume.Mute = muted);

    public bool SetAppVolume(string app, int volume) => ForApp(app, s => s.Control.SimpleAudioVolume.Volume = Math.Clamp(volume, 0, 100) / 100f);

    private bool ForApp(string app, Action<SessionEntry> set)
    {
        var any = false;
        lock (_gate)
            foreach (var s in _sessions.Values.Where(s => string.Equals(s.App, app, StringComparison.OrdinalIgnoreCase)))
                try { set(s); any = true; } catch (Exception e) { _log.LogDebug("Session of {App} vanished: {Msg}", app, e.Message); }
        return any;
    }

    private void RebuildSessions(bool raiseNew)
    {
        // One session manager per output device; new sessions are announced by OnSessionCreated.
        lock (_gate)
        {
            if (_managers.Count == 0 || _managers.Count != _devices.Count(d => Flow(d) == AudioFlow.Output))
            {
                _managers.Clear();
                foreach (var d in _devices.Where(d => Flow(d) == AudioFlow.Output))
                {
                    try
                    {
                        var m = d.AudioSessionManager;
                        m.OnSessionCreated += (_, _) => QueueSessions();
                        _managers.Add(m);
                    }
                    catch (Exception e) { _log.LogDebug("No session manager: {Msg}", e.Message); }
                }
            }
        }

        var fresh = new Dictionary<string, SessionEntry>();
        List<AudioSessionManager> managers;
        Dictionary<string, SessionEntry> old;
        lock (_gate) { managers = [.. _managers]; old = _sessions; }
        foreach (var m in managers)
        {
            try
            {
                m.RefreshSessions();
                var all = m.Sessions;
                for (var i = 0; i < all.Count; i++)
                {
                    var c = all[i];
                    string id;
                    try
                    {
                        if (c.State == AudioSessionState.AudioSessionStateExpired) { c.Dispose(); continue; }
                        id = c.GetSessionInstanceIdentifier;
                    }
                    catch { continue; }
                    if (fresh.ContainsKey(id)) { c.Dispose(); continue; }
                    if (old.TryGetValue(id, out var existing)) { fresh[id] = existing; c.Dispose(); continue; }
                    var entry = NewEntry(c);
                    if (entry == null) { c.Dispose(); continue; }
                    fresh[id] = entry;
                }
            }
            catch (Exception e) { _log.LogDebug("Session refresh failed: {Msg}", e.Message); }
        }

        List<AudioApp> appeared;
        lock (_gate)
        {
            foreach (var (id, s) in old)
                if (!fresh.ContainsKey(id)) Safe(() => { s.Control.Dispose(); return 0; }, 0);
            _sessions = fresh;
        }
        var apps = Apps();
        var names = apps.Select(a => a.App).ToHashSet();
        appeared = apps.Where(a => !_knownApps.Contains(a.App)).ToList();
        _knownApps = names;
        if (raiseNew) foreach (var a in appeared) Safe(() => { AppAppeared?.Invoke(a); return 0; }, 0);
        RaiseChanged();
    }

    private SessionEntry? NewEntry(AudioSessionControl c)
    {
        string app; string? exe = null; string? display = null;
        try
        {
            if (c.IsSystemSoundsSession) app = "system sounds";
            else
            {
                var pid = (int)c.GetProcessID;
                using var p = Process.GetProcessById(pid);
                app = p.ProcessName.ToLowerInvariant() + ".exe";
                try { exe = p.MainModule?.FileName; } catch { /* elevated or protected process */ }
                try { display = string.IsNullOrWhiteSpace(p.MainModule?.FileVersionInfo.FileDescription) ? null : p.MainModule!.FileVersionInfo.FileDescription; } catch { }
            }
        }
        catch { return null; } // process already gone
        var entry = new SessionEntry(c, app, exe, display);
        entry.OnVolume = RaiseChanged;
        entry.OnGone = QueueSessions;
        try { c.RegisterEventClient(entry); } catch { }
        return entry;
    }

    // ---------- notifications (IMMNotificationClient): never call Core Audio inside them, only schedule ----------

    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => QueueRebuild();
    public void OnDeviceAdded(string pwstrDeviceId) => QueueRebuild();
    public void OnDeviceRemoved(string deviceId) => QueueRebuild();
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) { if (role == Role.Console) QueueRebuild(); }
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    private void QueueRebuild()
    {
        if (Interlocked.Exchange(ref _rebuildQueued, 1) == 1) return;
        Task.Run(async () =>
        {
            await Task.Delay(150); // a plug-in burst sends several notifications
            Interlocked.Exchange(ref _rebuildQueued, 0);
            if (_disposed) return;
            try
            {
                RebuildDevices();
                lock (_gate) _managers.Clear();
                RebuildSessions(raiseNew: true);
            }
            catch (Exception e) { _log.LogWarning("Audio device refresh failed: {Msg}", e.Message); RaiseChanged(); }
        });
    }

    private void QueueSessions()
    {
        if (Interlocked.Exchange(ref _sessionsQueued, 1) == 1) return;
        Task.Run(async () =>
        {
            await Task.Delay(30);
            Interlocked.Exchange(ref _sessionsQueued, 0);
            if (_disposed) return;
            try { RebuildSessions(raiseNew: true); }
            catch (Exception e) { _log.LogWarning("Audio session refresh failed: {Msg}", e.Message); }
        });
    }

    private void RaiseChanged()
    {
        if (_disposed) return;
        // Off the COM callback thread, and never inside our lock.
        Task.Run(() => { try { Changed?.Invoke(); } catch (Exception e) { _log.LogWarning(e, "Audio change handler failed"); } });
    }

    private static T Safe<T>(Func<T> f, T fallback)
    {
        try { return f(); } catch { return fallback; }
    }

    public void Dispose()
    {
        _disposed = true;
        Safe(() => { _enumerator.UnregisterEndpointNotificationCallback(this); return 0; }, 0);
        lock (_gate)
        {
            foreach (var s in _sessions.Values) Safe(() => { s.Control.Dispose(); return 0; }, 0);
            foreach (var d in _devices) Safe(() => { d.Dispose(); return 0; }, 0);
            _sessions.Clear();
            _devices.Clear();
        }
        _enumerator.Dispose();
    }
}

/// <summary>Undocumented-but-stable IPolicyConfig (used by every "switch audio device" tool since Windows 7).</summary>
internal static class PolicyConfig
{
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(IntPtr a, IntPtr b);
        [PreserveSig] int GetDeviceFormat(IntPtr a, int b, IntPtr c);
        [PreserveSig] int ResetDeviceFormat(IntPtr a);
        [PreserveSig] int SetDeviceFormat(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int GetProcessingPeriod(IntPtr a, int b, IntPtr c, IntPtr d);
        [PreserveSig] int SetProcessingPeriod(IntPtr a, IntPtr b);
        [PreserveSig] int GetShareMode(IntPtr a, IntPtr b);
        [PreserveSig] int SetShareMode(IntPtr a, IntPtr b);
        [PreserveSig] int GetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int SetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
        [PreserveSig] int SetEndpointVisibility(IntPtr a, int b);
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient;

    public static void SetDefault(string deviceId)
    {
        var cfg = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            for (var role = 0; role < 3; role++) // console, multimedia, communications
            {
                var hr = cfg.SetDefaultEndpoint(deviceId, role);
                if (hr != 0) throw new ActionException("audio.device-not-found", $"Windows refused the switch (0x{hr:X8})");
            }
        }
        finally { Marshal.ReleaseComObject(cfg); }
    }
}
