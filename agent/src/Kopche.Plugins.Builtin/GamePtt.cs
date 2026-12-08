using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Platform;
using Kopche.Core.State;
using Microsoft.Extensions.Logging;

namespace Kopche.Plugins.Builtin;

/// <summary>
/// M32 "Game push-to-talk": while on, Kopche holds the game's push-to-talk key down so the party hears the person.
/// Games keep their mic open all the time, so Windows can't silence one game's mic; holding the game's own key is the
/// way that works. The key is held only while a program of the app group is in front (it goes to the window in front,
/// so it never reaches another program): Kopche lets go when the game leaves the front and presses again when it comes
/// back. Talk pauses it (<see cref="SetPaused"/>). When the person lets go of the same key on the real keyboard, the
/// game saw it go up: Kopche presses it again. Not remembered after a restart (the mic starts closed); let go on exit.
/// </summary>
public sealed class GamePushToTalk : IGamePushToTalk, IDisposable
{
    private sealed record Entry(string Group, string Key);

    private readonly IHeldKeys _keys;
    private readonly IForegroundWatcher _front;
    private readonly IAudioGroups _groups;
    private readonly ILogger _log;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _on = new(StringComparer.OrdinalIgnoreCase);   // id → entry
    private readonly HashSet<string> _active = new(StringComparer.OrdinalIgnoreCase);         // ids whose key is held now
    private readonly HashSet<string> _held = new(StringComparer.OrdinalIgnoreCase);           // keys Kopche holds down
    private readonly HashSet<string> _pausedBy = new(StringComparer.OrdinalIgnoreCase);       // "talk"

    public event Action? Changed;

    public GamePushToTalk(IHeldKeys keys, IForegroundWatcher front, IAudioGroups groups, ILogger<GamePushToTalk> log)
    {
        _keys = keys;
        _front = front;
        _groups = groups;
        _log = log;
        front.Changed += () => Apply();
        groups.Changed += () => Apply(); // the group's program list changed
        keys.ReleasedByHand += OnReleasedByHand;
    }

    /// <summary>"games|pause": one entry per app group + key (the state argument of the key's look).</summary>
    public static string Id(string group, string key) => $"{group.Trim()}|{NormalKey(key)}";
    public static string NormalKey(string key) => key.Trim().ToLowerInvariant();

    /// <summary>"group|key" → (group, key); null when it has no '|'.</summary>
    public static (string group, string key)? Split(string id) =>
        id.LastIndexOf('|') is var i and > 0 && i < id.Length - 1 ? (id[..i].Trim(), NormalKey(id[(i + 1)..])) : null;

    public bool GroupExists(string group) => _groups.HasApp(group, "") != null;
    public bool IsOn(string id) { lock (_gate) return _on.ContainsKey(Norm(id)); }

    /// <summary>On, but the key is not held now: the game is not in front, or Talk is on.</summary>
    public bool IsPaused(string id) { lock (_gate) { var n = Norm(id); return _on.ContainsKey(n) && !_active.Contains(n); } }

    /// <summary>Turns one game push-to-talk on / off (<paramref name="on"/> null = toggle). Returns the new state.</summary>
    public bool Set(string group, string key, bool? on)
    {
        key = NormalKey(key);
        _keys.Check(key);
        if (!GroupExists(group)) throw new ActionException("audio.group-not-found", $"no app group '{group}' (audio-groups.json)");
        var id = Id(group, key);
        bool now;
        lock (_gate)
        {
            now = on ?? !_on.ContainsKey(id);
            if (now) _on[id] = new Entry(group.Trim(), key); else _on.Remove(id);
        }
        _log.LogInformation("Game push-to-talk {Id} {State}", id, now ? "on" : "off");
        try { Apply(throwErrors: true); }
        catch
        {
            lock (_gate) _on.Remove(id);
            Apply();
            Changed?.Invoke();
            throw;
        }
        Changed?.Invoke(); // on / off also when nothing is held now (the game is not in front)
        return now;
    }

    public void SetPaused(string reason, bool paused)
    {
        lock (_gate) { if (paused ? !_pausedBy.Add(reason) : !_pausedBy.Remove(reason)) return; }
        _log.LogInformation("Game push-to-talk {Action} by {Reason}", paused ? "paused" : "resumed", reason);
        Apply();
    }

    /// <summary>Holds exactly the keys whose game is in front (nothing while paused), lets go of the rest.</summary>
    private void Apply(bool throwErrors = false)
    {
        Exception? error = null;
        bool changed;
        lock (_gate)
        {
            var front = _front.Current;
            var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_pausedBy.Count == 0 && front != null)
                foreach (var (id, e) in _on)
                    if (_groups.HasApp(e.Group, front) == true) active.Add(id);
            var want = active.Select(id => _on[id].Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var k in _held.Where(k => !want.Contains(k)).ToList())
            {
                try { _keys.Up(k); }
                catch (Exception e) { _log.LogWarning("Game push-to-talk: could not let go of {Key}: {Msg}", k, e.Message); }
                _held.Remove(k);
            }
            foreach (var k in want.Where(k => !_held.Contains(k)).ToList())
            {
                try { _keys.Down(k); _held.Add(k); }
                catch (Exception e)
                {
                    _log.LogWarning("Game push-to-talk: could not press {Key}: {Msg}", k, e.Message);
                    error ??= e;
                    active.RemoveWhere(id => string.Equals(_on[id].Key, k, StringComparison.OrdinalIgnoreCase));
                }
            }
            changed = !active.SetEquals(_active);
            if (changed) _log.LogInformation("Game push-to-talk: {Front} in front{Paused} -> {N} held", front ?? "(nothing)", _pausedBy.Count > 0 ? " (paused by " + string.Join(", ", _pausedBy) + ")" : "", active.Count);
            _active.Clear();
            _active.UnionWith(active);
        }
        if (changed) Changed?.Invoke();
        if (error != null && throwErrors) throw error;
    }

    /// <summary>The person let go of the key on the keyboard while Kopche holds it: the game stopped; press it again.</summary>
    private void OnReleasedByHand(string key)
    {
        lock (_gate)
        {
            if (!_held.Contains(key)) return;
            try { _keys.Down(key); _log.LogInformation("Game push-to-talk: {Key} let go by hand, held again", key); }
            catch (Exception e) { _log.LogWarning("Game push-to-talk: could not press {Key} again: {Msg}", key, e.Message); }
        }
    }

    private static string Norm(string id) => Split(id) is { } p ? Id(p.group, p.key) : id;

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var k in _held) { try { _keys.Up(k); } catch { } }
            _held.Clear();
            _on.Clear();
            _active.Clear();
        }
    }
}

/// <summary>game.ptt — Game push-to-talk on / off (<c>action</c> toggle / on / off; group, key).</summary>
public sealed class GamePttPlugin(GamePushToTalk ptt) : IActionPlugin
{
    public PluginInfo Info { get; } = new("game.ptt", "input");

    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        bool? on = (Param.OptString(step, "action") ?? "toggle") switch
        {
            "toggle" => null,
            "on" => true,
            "off" => false,
            var other => throw Param.Invalid("action", $"'{other}' must be toggle, on or off"),
        };
        ptt.Set(Param.OptString(step, "group") ?? "games", Param.OptString(step, "key") ?? "Pause", on);
        return Task.FromResult(StepResult.Success);
    }
}

/// <summary>
/// game.* state, argument "group|key": <c>game.ptt</c> = on (grey when there is no such app group);
/// <c>game.ptt.look</c> = "paused" while on but not held (the key's dynamic look); <c>game.ptt.badge</c> = "⏸" then.
/// </summary>
public sealed class GameStateProvider : IStateProvider
{
    private readonly GamePushToTalk _ptt;

    public GameStateProvider(GamePushToTalk ptt, IAudioGroups groups)
    {
        _ptt = ptt;
        ptt.Changed += () => Changed?.Invoke();
        groups.Changed += () => Changed?.Invoke();
    }

    public string Root => "game";
    public event Action? Changed;

    public string? Check(StateRef r)
    {
        if (r.Name is not ("game.ptt" or "game.ptt.look" or "game.ptt.badge")) return $"unknown state key '{r.Name}'";
        return r.Arg != null && GamePushToTalk.Split(r.Arg) != null ? null : $"'{r.Name}' needs 'group|key', like 'games|Pause'";
    }

    public object? Read(StateRef r)
    {
        var (group, _) = GamePushToTalk.Split(r.Arg!)!.Value;
        if (!_ptt.GroupExists(group)) return r.Name == "game.ptt" ? Unavailable.Value : null;
        return r.Name switch
        {
            "game.ptt" => _ptt.IsOn(r.Arg!),
            "game.ptt.look" => _ptt.IsPaused(r.Arg!) ? "paused" : null,
            _ => _ptt.IsPaused(r.Arg!) ? "⏸" : null,
        };
    }
}
