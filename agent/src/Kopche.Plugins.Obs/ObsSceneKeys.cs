using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Config;
using Kopche.Core.Layout;
using Microsoft.Extensions.Logging;

namespace Kopche.Plugins.Obs;

/// <summary>
/// <c>{ "generate": "obs.scenes" }</c>: one key per OBS scene, in OBS's order, amber while that scene is live.
/// Ids come from OBS's scene UUID, so a renamed scene keeps its key (and its position). The last known list is kept
/// in <c>obs-scenes.json</c>, so the keys stay on the deck (grey) while OBS is closed.
/// </summary>
public sealed class ObsSceneKeys : IKeyGenerator
{
    private readonly ILogger _log;
    private readonly string _file;
    private IReadOnlyList<ObsScene> _scenes;

    public ObsSceneKeys(ObsClient obs, AgentOptions options, ILogger<ObsSceneKeys> log)
    {
        _log = log;
        _file = Path.Combine(options.ConfigDir, "obs-scenes.json");
        _scenes = LoadCache();
        _obs = obs;
        obs.ScenesChanged += () => Take(obs.Scenes);
    }

    private readonly ObsClient _obs;

    /// <summary>Takes the scene list OBS already sent, if it came before anyone listened (Kopche started while OBS
    /// was open). Call after subscribing to <see cref="Changed"/> and <see cref="Renamed"/>.</summary>
    public void Sync() { if (_obs.Scenes != null) Take(_obs.Scenes); }

    private readonly object _lock = new();

    private void Take(IReadOnlyList<ObsScene>? scenes)
    {
        lock (_lock)
        {
            var now = scenes ?? [];
            if (now.SequenceEqual(_scenes)) return;
            // Same uuid, new name: renamed in OBS (also while Kopche was closed: _scenes then comes from the cache).
            var renamed = now.Select(n => (Old: _scenes.FirstOrDefault(p => p.Uuid == n.Uuid)?.Name, New: n.Name))
                .Where(r => r.Old != null && r.Old != r.New).Select(r => (r.Old!, r.New)).ToList();
            _scenes = now;
            SaveCache(now);
            _log.LogInformation("OBS scenes: {Scenes}", string.Join(", ", now.Select(s => s.Name)));
            if (renamed.Count > 0) Renamed?.Invoke(renamed);
            Changed?.Invoke();
        }
    }

    /// <summary>The last known OBS scenes (from OBS, or the cache while OBS is closed; empty = never seen).</summary>
    public IReadOnlyList<ObsScene> Known => _scenes;

    /// <summary>(old name, new name) of scenes renamed in OBS.</summary>
    public event Action<IReadOnlyList<(string Old, string New)>>? Renamed;

    public string Name => "obs.scenes";
    public event Action? Changed;

    public IReadOnlyList<GeneratedKey> Keys(string? template) =>
        _scenes.Select(s => new GeneratedKey(KeyId(s), template != null
            ? new JsonObject { ["template"] = template, ["params"] = new JsonObject { ["scene"] = s.Name } }
            : Def(s.Name))).ToList();

    /// <summary>A scene key: amber while live, grey with "!" when OBS has no such scene (M12b).</summary>
    public static JsonObject Def(string scene) => new()
    {
        ["label"] = scene,
        ["icon"] = "videocam",
        ["state"] = $"obs.scene.live('{Quote(scene)}')",
        ["dynamic"] = new JsonObject { ["badge"] = $"obs.scene.warning('{Quote(scene)}')" },
        ["looks"] = new JsonObject { ["on"] = new JsonObject { ["color"] = "amber" } },
        ["actions"] = new JsonArray(new JsonObject { ["do"] = "obs.scene", ["scene"] = scene }),
    };

    /// <summary>Text inside '…' in a state expression.</summary>
    public static string Quote(string s) => s.Replace("\\", "\\\\").Replace("'", "\\'");

    /// <summary>The scene a key shows, when it is a plain scene key (one obs.scene step with a scene name).</summary>
    public static string? SceneOf(JsonObject? def) =>
        def?["actions"] is JsonArray { Count: 1 } a && a[0] is JsonObject s && s["do"]?.GetValue<string>() == "obs.scene"
            ? s["scene"]?.GetValue<string>() : null;

    /// <summary>Key ids must match ^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}$.</summary>
    internal static string KeyId(ObsScene s)
    {
        var sb = new StringBuilder("obs-scene-");
        foreach (var c in s.Uuid) sb.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_');
        return sb.Length > 64 ? sb.ToString(0, 64) : sb.ToString();
    }

    private IReadOnlyList<ObsScene> LoadCache()
    {
        try
        {
            if (!File.Exists(_file)) return [];
            return JsonSerializer.Deserialize<List<ObsScene>>(File.ReadAllText(_file)) ?? [];
        }
        catch (Exception e) { _log.LogWarning("obs-scenes.json unreadable, starting empty: {Msg}", e.Message); return []; }
    }

    private void SaveCache(IReadOnlyList<ObsScene> scenes)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(scenes, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) { _log.LogWarning("Could not save obs-scenes.json: {Msg}", e.Message); }
    }
}
