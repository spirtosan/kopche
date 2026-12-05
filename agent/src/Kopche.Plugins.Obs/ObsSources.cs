using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Config;
using Kopche.Core.Editor;
using Microsoft.Extensions.Logging;

namespace Kopche.Plugins.Obs;

/// <summary>One source slot: a job ("Mic", "Discord", "Camera") and the OBS source that does it (followed by uuid).</summary>
public sealed record ObsSourceSlot(string Id, string? Source, string? SourceUuid);

/// <summary>
/// Source slots ("Private from stream"), kept in <c>obs-sources.json</c>: which OBS source is the mic, desktop audio,
/// game, Discord, music, camera and the private overlay. Picked once in the editors (OBS → Sources); the private keys
/// and the "What the stream hears" tile use them. A source renamed in OBS is followed by its uuid.
/// </summary>
public sealed class ObsSources : Kopche.Core.Backup.IReloadAfterRestore
{
    public sealed record Info(string Id, string Icon, bool Audio, (string en, string bg, string ru) Name);

    /// <summary>The fixed slots, in the order the editors show them.</summary>
    public static readonly Info[] All =
    [
        new("mic", "mic", true, ("Mic", "Микрофон", "Микрофон")),
        new("desktop", "desktop_windows", true, ("Desktop audio", "Звук на компютъра", "Звук компьютера")),
        new("game", "sports_esports", true, ("Game", "Игра", "Игра")),
        new("discord", "headset_mic", true, ("Discord (voice chat)", "Discord (гласов чат)", "Discord (голосовой чат)")),
        new("music", "music_note", true, ("Music", "Музика", "Музыка")),
        new("camera", "videocam", false, ("Camera", "Камера", "Камера")),
        new("overlay", "visibility_off", false, ("Private overlay", "Табела „Лично“", "Табличка «Лично»")),
    ];

    public static Info? Find(string id) => All.FirstOrDefault(i => i.Id == id);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly ObsClient _obs;
    private readonly ILogger _log;
    private readonly string _file;
    private readonly Lock _gate = new();
    private Dictionary<string, ObsSourceSlot> _slots;

    public event Action? Changed;

    public ObsSources(ObsClient obs, AgentOptions options, ILogger<ObsSources> log)
    {
        _obs = obs;
        _log = log;
        _file = Path.Combine(options.ConfigDir, "obs-sources.json");
        _slots = Load();
        obs.InputsChanged += Learn;
        Learn();
    }

    public ObsSourceSlot Get(string id) { lock (_gate) return _slots.GetValueOrDefault(id) ?? new ObsSourceSlot(id, null, null); }

    /// <summary>The OBS source name for a slot now; null when nothing is chosen.</summary>
    public string? Resolve(string id)
    {
        var slot = Get(id);
        if (slot.Source == null) return null;
        var inputs = _obs.Inputs;
        if (inputs == null || inputs.Count == 0 || inputs.Any(i => i.Name == slot.Source) || slot.SourceUuid == null) return slot.Source;
        return inputs.FirstOrDefault(i => i.Uuid == slot.SourceUuid)?.Name ?? slot.Source;
    }

    /// <summary>The slot's source exists in OBS now (true while the list is not known).</summary>
    public bool Found(string id) => Resolve(id) is { } name && (_obs.Inputs is not { Count: > 0 } all || all.Any(i => i.Name == name));

    public void Set(string id, string? source)
    {
        if (Find(id) == null) throw new EditException("edit.not-found", $"source slot '{id}'");
        source = string.IsNullOrWhiteSpace(source) ? null : source;
        if (source != null && _obs.Inputs is { Count: > 0 } known && known.All(i => i.Name != source))
            throw new EditException("edit.invalid", $"OBS has no source '{source}'");
        var uuid = source == null ? null : _obs.Inputs?.FirstOrDefault(i => i.Name == source)?.Uuid;
        lock (_gate) _slots[id] = new ObsSourceSlot(id, source, uuid);
        SaveAndTell();
    }

    private void Learn()
    {
        var inputs = _obs.Inputs;
        if (inputs == null || inputs.Count == 0) return;
        var changed = false;
        lock (_gate)
            foreach (var s in _slots.Values.ToList())
            {
                if (s.Source == null) continue;
                if (inputs.FirstOrDefault(i => i.Name == s.Source) is { } byName)
                {
                    if (s.SourceUuid != byName.Uuid) { _slots[s.Id] = s with { SourceUuid = byName.Uuid }; changed = true; }
                }
                else if (s.SourceUuid != null && inputs.FirstOrDefault(i => i.Uuid == s.SourceUuid) is { } renamed)
                {
                    _log.LogInformation("OBS source slot {Slot}: \"{Old}\" was renamed to \"{New}\"; following it", s.Id, s.Source, renamed.Name);
                    _slots[s.Id] = s with { Source = renamed.Name };
                    changed = true;
                }
            }
        if (changed) SaveAndTell();
    }

    public void ReloadFromDisk()
    {
        var slots = Load();
        lock (_gate) _slots = slots;
        Learn();
        Changed?.Invoke();
    }

    private sealed record FileShape(List<ObsSourceSlot> Slots);

    private Dictionary<string, ObsSourceSlot> Load()
    {
        try
        {
            if (File.Exists(_file))
                return (JsonSerializer.Deserialize<FileShape>(File.ReadAllText(_file), Json)?.Slots ?? [])
                    .Where(s => Find(s.Id) != null).GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        }
        catch (Exception e) { _log.LogWarning("obs-sources.json unreadable, starting empty: {Msg}", e.Message); }
        return [];
    }

    private void SaveAndTell()
    {
        List<ObsSourceSlot> copy;
        lock (_gate) copy = All.Select(i => _slots.GetValueOrDefault(i.Id)).OfType<ObsSourceSlot>().ToList();
        try
        {
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new FileShape(copy), Json));
            File.Move(tmp, _file, overwrite: true);
        }
        catch (Exception e) { _log.LogWarning("Could not save obs-sources.json: {Msg}", e.Message); }
        Changed?.Invoke();
    }
}

/// <summary>
/// The editors' "OBS sources" part (section <c>obs.sources</c>). <c>section</c> answers
/// <c>{ connected, sources[]{name, kind}, slots[]{ id, name, icon, audio, source?, found } }</c>; <c>section-change</c>
/// takes <c>{ action: set, slot, source }</c> (source null = none).
/// </summary>
public sealed class ObsSourcesSection(ObsClient obs, ObsSources sources) : IEditorSection
{
    public string Id => "obs.sources";

    public JsonObject Get(string? locale, ILayoutStore layout) => new()
    {
        ["connected"] = obs.IsConnected,
        ["sources"] = new JsonArray((obs.Inputs ?? []).Select(i => (JsonNode)new JsonObject { ["name"] = i.Name, ["kind"] = i.Kind }).ToArray()),
        ["slots"] = new JsonArray(ObsSources.All.Select(info =>
        {
            var o = new JsonObject
            {
                ["id"] = info.Id, ["name"] = Lang.Pick(locale, info.Name), ["icon"] = info.Icon, ["audio"] = info.Audio,
                ["found"] = sources.Get(info.Id).Source == null || sources.Found(info.Id),
            };
            if (sources.Resolve(info.Id) is { } src) o["source"] = src;
            return (JsonNode)o;
        }).ToArray()),
    };

    public Task<JsonObject?> ChangeAsync(JsonObject change, string? locale, ILayoutStore layout)
    {
        if (change["action"]?.GetValue<string>() != "set") throw new EditException("edit.invalid", "change.action must be set");
        var slot = change["slot"]?.GetValue<string>() ?? throw new EditException("edit.invalid", "'slot' is missing");
        sources.Set(slot, change["source"]?.GetValue<string>());
        return Task.FromResult<JsonObject?>(null);
    }
}
