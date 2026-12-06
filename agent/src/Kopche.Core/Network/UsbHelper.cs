using Kopche.Core.Config;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Network;

/// <summary>
/// M22: the USB cable route (adb reverse) and where its adb comes from: an installed adb (Android Studio, PATH, the
/// "adbPath" setting) first, else Kopche's own copy of Google's adb (downloaded once when the user agrees, see
/// <see cref="AdbSetup"/>).
/// </summary>
public sealed class UsbHelper(AgentOptions options, ILogger<UsbHelper> log) : IDisposable
{
    private readonly object _gate = new();
    private AdbWatcher? _watcher;
    private int _port;
    private bool _downloading;

    /// <summary>Downloads Google's adb (tests replace it).</summary>
    public Func<CancellationToken, Task<string>> Download { get; set; } = async ct =>
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        return await AdbSetup.DownloadAsync(http, ct);
    };

    /// <summary>Finds an adb (tests replace it).</summary>
    public Func<string?, string?> Find { get; set; } = AdbWatcher.FindAdb;

    public event Action? Changed;

    /// <summary>"off" (turned off in settings), "installed" (an adb that was already on this PC), "kopche" (Kopche's own
    /// copy of Google's adb), "downloading", "missing".</summary>
    public string Status
    {
        get
        {
            if (!options.AutoAdbReverse) return "off";
            lock (_gate)
            {
                if (_downloading) return "downloading";
                if (_watcher == null) return "missing";
                return Path.GetFullPath(_watcher.AdbPath).Equals(Path.GetFullPath(AdbSetup.OwnAdb), StringComparison.OrdinalIgnoreCase) ? "kopche" : "installed";
            }
        }
    }

    public string? AdbPath { get { lock (_gate) return _watcher?.AdbPath; } }

    public IReadOnlyCollection<string> ReversedSerials { get { lock (_gate) return _watcher?.ReversedSerials ?? []; } }

    public void Start(int port)
    {
        _port = port;
        if (!options.AutoAdbReverse) return;
        lock (_gate) _watcher = AdbWatcher.Start(options.AdbPath, port, log, Find);
    }

    /// <summary>Downloads Google's adb and starts the cable route with it. Throws <see cref="AdbSetupException"/>.</summary>
    public async Task SetUpAsync(CancellationToken ct = default)
    {
        if (!options.AutoAdbReverse) throw new AdbSetupException("adb.off", "The USB cable route is turned off in settings.json (autoAdbReverse).");
        lock (_gate)
        {
            if (_watcher != null) return; // already working
            if (_downloading) throw new AdbSetupException("adb.busy", "It is downloading already.");
            _downloading = true;
        }
        Changed?.Invoke();
        try
        {
            var path = await Download(ct);
            lock (_gate)
            {
                _watcher?.Dispose();
                _watcher = AdbWatcher.Start(path, _port, log);
            }
            log.LogInformation("USB helper: Google's adb {Version} set up at {Path}", AdbSetup.Version() ?? "?", path);
        }
        finally
        {
            lock (_gate) _downloading = false;
            Changed?.Invoke();
        }
    }

    public void Dispose()
    {
        lock (_gate) { _watcher?.Dispose(); _watcher = null; }
    }
}
