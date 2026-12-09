using System.Diagnostics;
using Kopche.Core.Actions;
using Kopche.Core.Platform;

namespace Kopche.Plugins.Builtin;

/// <summary><c>audio.devices</c>: "mic" and "speakers" (the defaults) first, then every active device by name.</summary>
public sealed class AudioDevicesOptions(IAudioService audio) : IOptionsSource
{
    public string Id => "audio.devices";

    public Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct)
    {
        var list = new List<OptionItem> { new("mic", "Default mic"), new("speakers", "Default speakers") };
        list.AddRange(audio.Devices().OrderBy(d => d.Flow).ThenBy(d => d.Name)
            .Select(d => new OptionItem(d.Name, (d.Flow == AudioFlow.Input ? "🎤 " : "🔊 ") + d.Name)));
        return Task.FromResult<IReadOnlyList<OptionItem>>(list);
    }
}

/// <summary><c>audio.apps</c>: apps playing sound now, then apps that played sound before.</summary>
public sealed class AudioAppsOptions(IAudioService audio, AudioGroups groups) : IOptionsSource
{
    public string Id => "audio.apps";

    public Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct)
    {
        var list = new List<OptionItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in audio.Apps().OrderBy(a => a.DisplayName ?? a.App))
            if (seen.Add(a.App)) list.Add(new(a.App, a.DisplayName is { Length: > 0 } n ? $"{n} ({a.App})" : a.App));
        foreach (var (app, name) in groups.SeenApps)
            if (seen.Add(app)) list.Add(new(app, name is { Length: > 0 } ? $"{name} ({app})" : app));
        return Task.FromResult<IReadOnlyList<OptionItem>>(list);
    }
}

/// <summary><c>audio.groups</c>: the groups in audio-groups.json.</summary>
public sealed class AudioGroupsOptions(AudioGroups groups) : IOptionsSource
{
    public string Id => "audio.groups";

    public Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<OptionItem>>(groups.GroupNames.Select(g => new OptionItem(g)).ToList());
}

/// <summary><c>apps.installed</c>: Start menu shortcuts (this user's and everyone's), value = the shortcut path.</summary>
public sealed class InstalledAppsOptions : IOptionsSource
{
    public string Id => "apps.installed";

    public Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct) => Task.Run(() =>
    {
        var byName = new SortedDictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) })
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }); }
            catch { continue; }
            foreach (var f in files)
            {
                var name = Path.GetFileNameWithoutExtension(f);
                if (name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                byName.TryAdd(name, f);
            }
        }
        return (IReadOnlyList<OptionItem>)byName.Select(p => new OptionItem(p.Value, p.Key)).ToList();
    }, ct);
}

/// <summary><c>apps.running</c>: programs with a window right now (process name, e.g. "obs64.exe").</summary>
public sealed class RunningAppsOptions : IOptionsSource
{
    public string Id => "apps.running";

    public Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct) => Task.Run(() =>
    {
        var list = new SortedDictionary<string, OptionItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.MainWindowHandle == IntPtr.Zero || string.IsNullOrEmpty(p.MainWindowTitle)) continue;
                var exe = p.ProcessName + ".exe";
                list.TryAdd(exe, new OptionItem(exe, $"{p.MainWindowTitle} ({exe})"));
            }
            catch { /* exited or not ours */ }
            finally { p.Dispose(); }
        }
        return (IReadOnlyList<OptionItem>)list.Values.ToList();
    }, ct);
}

/// <summary>Twitch categories for "Twitch: game and title": searched on Twitch as you type (the key keeps the name).</summary>
public sealed class TwitchCategoriesOptions(Kopche.Core.Twitch.TwitchService twitch) : IOptionsSource
{
    public string Id => "twitch.categories";

    public async Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct) => await List(null, ct);

    public async Task<IReadOnlyList<OptionItem>> SearchAsync(string? locale, string query, CancellationToken ct) => await List(query, ct);

    private async Task<IReadOnlyList<OptionItem>> List(string? query, CancellationToken ct)
    {
        try { return (await twitch.CategoriesAsync(query, ct)).Select(n => new OptionItem(n)).ToList(); }
        catch (Exception e) when (e is ActionException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return []; }
    }
}
