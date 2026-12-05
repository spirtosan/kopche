namespace Kopche.Core.Hosting;

/// <summary>Watches layouts/ and recipes/ for changes and calls back once per burst (300 ms debounce).</summary>
public sealed class ConfigWatcher : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Timer _debounce;

    public ConfigWatcher(string configDir, Action onChange)
    {
        _debounce = new Timer(_ => onChange(), null, Timeout.Infinite, Timeout.Infinite);
        foreach (var sub in new[] { "layouts", "recipes" })
        {
            var dir = Path.Combine(configDir, sub);
            if (!Directory.Exists(dir)) continue;
            var w = new FileSystemWatcher(dir, "*.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            w.Changed += Trigger; w.Created += Trigger; w.Deleted += Trigger; w.Renamed += Trigger;
            _watchers.Add(w);
        }
    }

    private void Trigger(object? sender, FileSystemEventArgs e) => _debounce.Change(300, Timeout.Infinite);

    public void Dispose()
    {
        foreach (var w in _watchers) w.Dispose();
        _debounce.Dispose();
    }
}
