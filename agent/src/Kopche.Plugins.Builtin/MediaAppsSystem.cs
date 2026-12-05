using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Platform;
using Kopche.Core.State;

namespace Kopche.Plugins.Builtin;

// ---------- media ----------

/// <summary>
/// media.* state: what Windows' media session reports (no player = not playing, no title). media.art is the hash of the
/// album art, stored in images/ like a custom picture so decks fetch it from /img (only the current one is kept).
/// </summary>
public sealed class MediaStateProvider : IStateProvider
{
    private static readonly HashSet<string> Known = ["media.playing", "media.title", "media.artist", "media.app", "media.art"];
    private readonly IMediaService _media;
    private readonly string? _imagesDir;
    private readonly Lock _gate = new();
    private string? _artFile;   // the album art file written last (deleted when the art changes)
    private string? _artHash;   // set only once its file exists, so a deck never asks for a missing picture

    public MediaStateProvider(IMediaService media, Kopche.Core.Config.AgentOptions? options = null)
    {
        _media = media;
        _imagesDir = options != null ? Path.Combine(options.ConfigDir, "images") : null;
        media.Changed += () => { StoreArt(); Changed?.Invoke(); };
        StoreArt();
    }

    public string Root => "media";
    public event Action? Changed;

    public string? Check(StateRef r) =>
        !Known.Contains(r.Name) ? $"unknown state key '{r.Name}'" : r.Arg != null ? $"'{r.Name}' takes no argument" : null;

    public object? Read(StateRef r)
    {
        var now = _media.Current;
        return r.Name switch
        {
            "media.playing" => now?.Playing ?? false,
            "media.title" => now?.Title,
            "media.artist" => now?.Artist,
            "media.app" => now?.App,
            "media.art" => _artHash,
            _ => null,
        };
    }

    private void StoreArt()
    {
        lock (_gate)
        {
            var hash = _media.Current?.ArtHash;
            if (hash == _artHash || _imagesDir == null) return;
            string? written = null, shown = null;
            try
            {
                if (hash != null)
                {
                    var existing = new[] { "png", "jpg" }.Select(x => Path.Combine(_imagesDir, $"{hash}.{x}")).FirstOrDefault(File.Exists);
                    if (existing != null) shown = hash; // the same picture is a key icon too: use it, never delete it
                    else if (_media.Art(hash) is { } bytes)
                    {
                        Directory.CreateDirectory(_imagesDir);
                        written = Path.Combine(_imagesDir, $"{hash}.{(bytes[0] == 0x89 ? "png" : "jpg")}");
                        File.WriteAllBytes(written, bytes);
                        shown = hash;
                    }
                }
                if (_artFile != null) File.Delete(_artFile);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            (_artFile, _artHash) = (written, shown);
        }
    }
}

public sealed class MediaPlugin(string id, MediaCommand command, IMediaService media) : IActionPlugin
{
    public PluginInfo Info { get; } = new(id, "media");

    public async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        await media.SendAsync(command, ct);
        return StepResult.Success;
    }
}

// ---------- apps ----------

/// <summary>app.running('x.exe') — is a process with that name running.</summary>
public sealed class AppStateProvider : IStateProvider
{
    private readonly IProcessService _processes;

    public AppStateProvider(IProcessService processes)
    {
        _processes = processes;
        processes.Changed += () => Changed?.Invoke();
    }

    public string Root => "app";
    public event Action? Changed;

    public string? Check(StateRef r) => r.Name switch
    {
        "app.running" => r.Arg != null ? null : "'app.running' needs the program, e.g. app.running('obs64.exe')",
        "app.foreground" => "'app.foreground' arrives with auto profiles (M6)",
        _ => $"unknown state key '{r.Name}'",
    };

    public object? Read(StateRef r) => r.Name == "app.running" && r.Arg != null ? _processes.IsRunning(r.Arg) : Unavailable.Value;
}

/// <summary>app.launch — start a program/script in front (noFocus=true: quietly), only if not running (else bring it to the front).
/// A plain name with no folder or extension ("calculator") is looked up in the "All apps" list by name.</summary>
public sealed class AppLaunchPlugin(IProcessService processes, IEnumerable<IOptionsSource> sources) : IActionPlugin
{
    public PluginInfo Info { get; } = new("app.launch", "app", DefaultTimeoutMs: 15000);

    public async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var window = (Param.OptString(step, "window") ?? "normal") switch
        {
            "normal" => WindowMode.Normal,
            "minimized" => WindowMode.Minimized,
            "hidden" => WindowMode.Hidden,
            _ => throw Param.Invalid("window", "must be normal, minimized or hidden"),
        };
        var path = await ByNameAsync(Param.String(step, "path"), ct);
        var req = new LaunchRequest(path, Param.OptString(step, "args"), Param.OptString(step, "workDir"),
            window, Param.Bool(step, "noFocus", false), Param.Bool(step, "ifNotRunning", true)); // shown in front unless a recipe asks for quiet
        var outcome = await processes.LaunchAsync(req, ct);
        ctx.Log.LogLaunch(ctx.KeyId, req.Path, outcome);
        return StepResult.Success;
    }

    /// <summary>"calculator" → the "All apps" entry named so (exact, else the only name starting with it); anything else as is.</summary>
    private async Task<string> ByNameAsync(string path, CancellationToken ct)
    {
        var name = path.Trim();
        if (name.Length == 0 || name.IndexOfAny(['\\', '/', ':', '.']) >= 0) return path;
        if (sources.FirstOrDefault(s => s.Id == "apps.installed") is not { } apps) return path;
        IReadOnlyList<OptionItem> list;
        try { list = await apps.GetAsync(ct); } catch (Exception) when (!ct.IsCancellationRequested) { return path; }
        var hit = list.FirstOrDefault(o => string.Equals(o.Label, name, StringComparison.OrdinalIgnoreCase));
        if (hit is null && list.Where(o => o.Label?.StartsWith(name, StringComparison.OrdinalIgnoreCase) == true).Take(2).ToList() is [var only]) hit = only;
        return hit?.Value ?? path;
    }
}

/// <summary>app.close — close all processes with that name (WM_CLOSE first; kill after timeoutMs when kill=true).</summary>
public sealed class AppClosePlugin(IProcessService processes) : IActionPlugin
{
    public PluginInfo Info { get; } = new("app.close", "app", DefaultTimeoutMs: 15000);

    public async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        await processes.CloseAsync(Param.String(step, "app"), Param.Bool(step, "kill", false), Param.OptInt(step, "waitMs") ?? 3000, ct);
        return StepResult.Success;
    }
}

// ---------- web, files, system ----------

public sealed class UrlOpenPlugin(ISystemService system) : IActionPlugin
{
    public PluginInfo Info { get; } = new("url.open", "web");

    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var url = Param.String(step, "url").Trim();
        // "twitch.tv/name" or "www.site.com": people leave out https://, browsers add it too.
        if (!System.Text.RegularExpressions.Regex.IsMatch(url, "^[a-zA-Z][a-zA-Z0-9+.-]*://")) url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
            throw new ActionException("url.invalid", url);
        system.OpenUrl(u.AbsoluteUri, Param.OptString(step, "browser"));
        return Task.FromResult(StepResult.Success);
    }
}

public sealed class FileOpenPlugin(ISystemService system) : IActionPlugin
{
    public PluginInfo Info { get; } = new("file.open", "app");

    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        system.OpenFile(Environment.ExpandEnvironmentVariables(Param.String(step, "path")));
        return Task.FromResult(StepResult.Success);
    }
}

public sealed class SystemLockPlugin(ISystemService system) : IActionPlugin
{
    public PluginInfo Info { get; } = new("system.lock", "system");

    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        system.Lock();
        return Task.FromResult(StepResult.Success);
    }
}

// ---------- OBS placeholder ----------

/// <summary>Until the OBS client lands (M4), obs.* keys are valid but "unavailable" (grey) instead of config errors.</summary>
public sealed class ObsPlaceholderProvider : IStateProvider
{
    public string Root => "obs";
    public event Action? Changed { add { } remove { } }
    public string? Check(StateRef r) => null;
    public object? Read(StateRef r) => Unavailable.Value;
}

internal static class LogExtensions
{
    public static void LogLaunch(this Microsoft.Extensions.Logging.ILogger log, string key, string path, LaunchOutcome outcome) =>
        Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(log, "{Key}: {Path} → {Outcome}", key, path, outcome);
}
