using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Config;
using Microsoft.Extensions.Logging;

namespace Kopche.Plugins.Obs;

/// <summary>One scene slot: a named job ("BRB", "Gameplay") and the OBS scene that does it.</summary>
/// <param name="Name">A string the user typed, or { en, bg, ru } for the built-in slots.</param>
/// <param name="SceneUuid">OBS's id of the scene, so a rename in OBS is followed.</param>
public sealed record ObsSlot(string Id, JsonNode? Name, string? Scene, string? SceneUuid)
{
    public string NameIn(string? locale) => Name switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonObject o => (o[Lang.Code(locale)] ?? o["en"])?.GetValue<string>() ?? Id,
        _ => Id,
    };
}

/// <summary>
/// Scene slots (M12), kept in <c>obs-slots.json</c> (agent-owned; <c>obs-scenes.json</c> is the scene-key cache of
/// <see cref="ObsSceneKeys"/>, a different file): set up in the editors' "OBS scenes" section, used by
/// the Go live / BRB / "switch to slot" actions and by <c>obs.role('id')</c>. Four built-in slots (starting, main, brb,
/// ending) always exist, maybe empty; people add their own. On first run the old settings.json <c>obs.roles</c> are
/// imported. A scene renamed in OBS is followed by its uuid (also when it happened while Kopche was closed).
/// </summary>
public sealed class ObsSlots : Kopche.Core.Backup.IReloadAfterRestore
{
    public static readonly string[] BuiltIn = ["starting", "main", "brb", "ending"];
    private static readonly Dictionary<string, (string en, string bg, string ru)> BuiltInNames = new()
    {
        ["starting"] = ("Starting", "Начало", "Начало"),
        ["main"] = ("Main", "Основна", "Основная"),
        ["brb"] = ("BRB", "BRB", "BRB"),
        ["ending"] = ("Ending", "Край", "Конец"),
    };
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly ObsClient _obs;
    private readonly ILogger<ObsSlots> _log;
    private readonly string _file;
    private readonly AgentOptions _options;
    private readonly Lock _gate = new();
    private List<ObsSlot> _slots;

    public event Action? Changed;

    public ObsSlots(ObsClient obs, AgentOptions options, ILogger<ObsSlots> log)
    {
        _obs = obs;
        _log = log;
        _file = Path.Combine(options.ConfigDir, "obs-slots.json");
        _options = options;
        _slots = Load(options);
        obs.ScenesChanged += Learn;
        Learn();
    }

    /// <summary>A restore point or an import put another obs-slots.json in place.</summary>
    public void ReloadFromDisk()
    {
        var slots = Load(_options);
        lock (_gate) _slots = slots;
        Learn();
        Changed?.Invoke();
    }

    public IReadOnlyList<ObsSlot> All { get { lock (_gate) return _slots.ToList(); } }

    public ObsSlot? Get(string id) { lock (_gate) return _slots.FirstOrDefault(s => s.Id == id); }

    /// <summary>The OBS scene name for a slot right now; null when the slot is empty or unknown.</summary>
    public string? Resolve(string id)
    {
        // Read-only (called while key looks are worked out): a rename not saved yet is followed here by uuid;
        // Learn() on ScenesChanged stores it.
        if (Get(id) is not { Scene: { } scene } slot) return null;
        var scenes = _obs.Scenes;
        if (scenes == null || scenes.Count == 0 || scenes.Any(s => s.Name == scene) || slot.SceneUuid == null) return scene;
        return scenes.FirstOrDefault(s => s.Uuid == slot.SceneUuid)?.Name ?? scene;
    }

    // ---------- editing (the editors' "OBS scenes" section) ----------

    public void SetScene(string id, string? scene)
    {
        Update(id, s => s with { Scene = string.IsNullOrWhiteSpace(scene) ? null : scene, SceneUuid = Uuid(scene) });
    }

    public string Add(string name)
    {
        name = CleanName(name);
        string id;
        lock (_gate)
        {
            do id = "s-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(3)).ToLowerInvariant(); while (_slots.Any(s => s.Id == id));
            _slots.Add(new ObsSlot(id, JsonValue.Create(name), null, null));
        }
        SaveAndTell();
        return id;
    }

    public void Rename(string id, string name)
    {
        name = CleanName(name);
        Update(id, s => s with { Name = JsonValue.Create(name) });
    }

    public void Delete(string id)
    {
        if (BuiltIn.Contains(id)) throw new Kopche.Core.Editor.EditException("edit.invalid", "the 4 built-in slots can't be deleted (leave them empty instead)");
        lock (_gate)
            if (_slots.RemoveAll(s => s.Id == id) == 0) throw new Kopche.Core.Editor.EditException("edit.not-found", $"slot '{id}'");
        SaveAndTell();
    }

    private static string CleanName(string name)
    {
        name = name.Trim();
        if (name.Length is 0 or > 40) throw new Kopche.Core.Editor.EditException("edit.invalid", "a slot name needs 1–40 characters");
        return name;
    }

    private void Update(string id, Func<ObsSlot, ObsSlot> change)
    {
        lock (_gate)
        {
            var i = _slots.FindIndex(s => s.Id == id);
            if (i < 0) throw new Kopche.Core.Editor.EditException("edit.not-found", $"slot '{id}'");
            _slots[i] = change(_slots[i]);
        }
        SaveAndTell();
    }

    private string? Uuid(string? scene) => scene == null ? null : _obs.Scenes?.FirstOrDefault(s => s.Name == scene)?.Uuid;

    // ---------- following OBS ----------

    private void Learn()
    {
        var scenes = _obs.Scenes;
        if (scenes == null || scenes.Count == 0) return;
        var changed = false;
        lock (_gate)
            for (var i = 0; i < _slots.Count; i++)
            {
                var s = _slots[i];
                if (s.Scene == null) continue;
                if (scenes.FirstOrDefault(x => x.Name == s.Scene) is { } byName)
                {
                    if (s.SceneUuid != byName.Uuid) { _slots[i] = s with { SceneUuid = byName.Uuid }; changed = true; }
                }
                else if (s.SceneUuid != null && scenes.FirstOrDefault(x => x.Uuid == s.SceneUuid) is { } renamed)
                {
                    _log.LogInformation("OBS slot {Slot}: scene \"{Old}\" was renamed to \"{New}\"; following it", s.Id, s.Scene, renamed.Name);
                    _slots[i] = s with { Scene = renamed.Name };
                    changed = true;
                }
            }
        if (changed) SaveAndTell();
    }

    // ---------- file ----------

    private sealed record FileShape(List<ObsSlot> Slots);

    private List<ObsSlot> Load(AgentOptions options)
    {
        List<ObsSlot> slots = [];
        try
        {
            if (File.Exists(_file)) slots = JsonSerializer.Deserialize<FileShape>(File.ReadAllText(_file), Json)?.Slots ?? [];
        }
        catch (Exception e) { _log.LogWarning("obs-slots.json unreadable, starting from the defaults: {Msg}", e.Message); }
        var fresh = slots.Count == 0;
        // The built-in slots always exist, first and in this order.
        var builtIn = BuiltIn.Select(id => slots.FirstOrDefault(s => s.Id == id) ?? new ObsSlot(id, null, null, null))
            .Select(s => s with { Name = s.Name ?? Names(s.Id) }).ToList();
        slots = [.. builtIn, .. slots.Where(s => !BuiltIn.Contains(s.Id) && !string.IsNullOrEmpty(s.Id))];
        if (fresh)
        {
            // First run with slots: take the scenes chosen in settings.json obs.roles (M4) and their known uuids.
            var oldUuids = ReadOldUuids();
            for (var i = 0; i < slots.Count; i++)
                if (options.ObsRoles.TryGetValue(slots[i].Id, out var scene))
                    slots[i] = slots[i] with { Scene = scene, SceneUuid = oldUuids.GetValueOrDefault(scene) };
            Write(slots);
        }
        return slots;
    }

    private Dictionary<string, string> ReadOldUuids()
    {
        try
        {
            var old = Path.Combine(Path.GetDirectoryName(_file)!, "obs-roles.json");
            return File.Exists(old) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(old)) ?? [] : [];
        }
        catch (Exception) { return []; }
    }

    private static JsonNode Names(string id) => BuiltInNames.TryGetValue(id, out var n)
        ? new JsonObject { ["en"] = n.en, ["bg"] = n.bg, ["ru"] = n.ru }
        : JsonValue.Create(id);

    private void SaveAndTell()
    {
        List<ObsSlot> copy;
        lock (_gate) copy = _slots.ToList();
        Write(copy);
        Changed?.Invoke();
    }

    private void Write(List<ObsSlot> slots)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new FileShape(slots), Json));
            File.Move(tmp, _file, overwrite: true);
        }
        catch (Exception e) { _log.LogWarning("Could not save obs-slots.json: {Msg}", e.Message); }
    }
}
