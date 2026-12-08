using System.Globalization;
using Kopche.Core.Layout;
using Kopche.Core.Protocol;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.State;

/// <summary>
/// Turns live state into key looks (truth rule): every key's <c>state</c> expression is evaluated against the
/// <see cref="StateHub"/> whenever a provider reports a change; only keys whose look really changed reach the
/// <see cref="StateStore"/> (which bumps seq and broadcasts).
/// </summary>
public sealed class KeyLooks
{
    private sealed record Compiled(Expr? State, string? StateError, Dictionary<string, Expr> Dynamic, IReadOnlyList<string> Actions);

    /// <summary>M19: the badge of a key whose action is turned off in the PC settings (grey, a tap says why).</summary>
    public const string TurnedOffBadge = "⊘";

    private readonly StateStore _store;
    private readonly StateHub _hub;
    private readonly ILogger _log;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _running = [];
    private Dictionary<string, Compiled> _keys = new();

    private VarStore? _vars;

    /// <summary>Set once by the host: lets key states read recipe variables ($name).</summary>
    public void UseVars(VarStore vars) => _vars = vars;

    private object? ReadVar(string name) => _vars?.Get(name);

    private Func<string, bool>? _turnedOff;

    /// <summary>Set once by the host (M19): is this action turned off now? Call <see cref="Refresh"/> when that changes.</summary>
    public void UseTurnedOff(Func<string, bool> turnedOff) => _turnedOff = turnedOff;

    public KeyLooks(StateStore store, StateHub hub, ILogger<KeyLooks> log)
    {
        _store = store;
        _hub = hub;
        _log = log;
        hub.Changed += Refresh;
    }

    /// <summary>Config problems found while compiling (key id → message). Shown as the "error" look with a "config" badge.</summary>
    public IReadOnlyDictionary<string, string> ConfigErrors
    {
        get { lock (_gate) return _keys.Where(k => k.Value.StateError != null).ToDictionary(k => k.Key, k => k.Value.StateError!); }
    }

    /// <summary>Compiles all key expressions of a (re)loaded layout and refreshes every look.</summary>
    public void Load(LayoutConfig cfg)
    {
        var compiled = new Dictionary<string, Compiled>();
        foreach (var (id, key) in cfg.Keys)
        {
            Expr? state = null;
            string? error = null;
            var dyn = new Dictionary<string, Expr>();
            try
            {
                if (key.State != null) state = Expr.Parse(key.State);
                foreach (var (field, node) in key.Dynamic ?? [])
                    if (field is "label" or "icon" or "badge" or "value" or "image" or "pulse" or "chips" or "look" && node?.GetValue<string>() is { } text)
                        dyn[field] = Expr.Parse(text);
                foreach (var r in (state?.Refs() ?? []).Concat(dyn.Values.SelectMany(d => d.Refs())))
                    if (_hub.Check(r) is { } problem) throw new ExprException(problem, 0);
            }
            catch (ExprException e)
            {
                error = $"key '{id}': {e.Message}";
                state = null;
                dyn.Clear();
                _log.LogWarning("Config error: {Error}", error);
            }
            compiled[id] = new Compiled(state, error, dyn, Kopche.Core.Actions.StepActions.Used(key, cfg.Recipes));
        }
        lock (_gate) _keys = compiled;
        Refresh();
    }

    /// <summary>Re-reads every input and pushes changed looks. Cheap: a handful of keys, cached sources.</summary>
    public void Refresh()
    {
        lock (_gate)
        {
            foreach (var id in _keys.Keys) Push(id);
        }
    }

    /// <summary>Every state key the current layout reads (diagnostics, test endpoint).</summary>
    public IReadOnlyList<StateRef> UsedRefs()
    {
        lock (_gate)
            return _keys.Values
                .SelectMany(c => (c.State?.Refs() ?? []).Concat(c.Dynamic.Values.SelectMany(d => d.Refs())))
                .Distinct().ToList();
    }

    /// <summary>Evaluates a key's state now (for picking the on/off branch). True, false, or <see cref="Unavailable"/>.</summary>
    public object Evaluate(string keyId)
    {
        lock (_gate)
        {
            if (!_keys.TryGetValue(keyId, out var c) || c.State == null) return false;
            var v = c.State.Evaluate(_hub.Read, ReadVar);
            return v is Unavailable ? Unavailable.Value : Expr.Truthy(v);
        }
    }

    public void SetRunning(string keyId, bool running)
    {
        lock (_gate)
        {
            if (running ? !_running.Add(keyId) : !_running.Remove(keyId)) return;
            Push(keyId);
        }
    }

    private void Push(string id)
    {
        var c = _keys[id];
        KeyState state;
        if (c.StateError != null)
            state = new KeyState { Look = "error", Badge = "config" };
        else if (_turnedOff != null && c.Actions.Any(_turnedOff))
            state = new KeyState { Look = "unavailable", Badge = TurnedOffBadge }; // M19: risky action off on the PC
        else
        {
            var look = "off";
            if (c.State != null)
            {
                var v = c.State.Evaluate(_hub.Read, ReadVar);
                look = v is Unavailable ? "unavailable" : Expr.Truthy(v) ? "on" : "off";
            }
            // M32: dynamic.look names another look while the key is on or off (e.g. "paused": on but waiting).
            if (look != "unavailable" && Text(c.Dynamic.GetValueOrDefault("look")) is { } other && other is "on" or "off" or "paused") look = other;
            state = new KeyState
            {
                Look = look,
                Label = Text(c.Dynamic.GetValueOrDefault("label")),
                Icon = Text(c.Dynamic.GetValueOrDefault("icon")),
                Badge = Text(c.Dynamic.GetValueOrDefault("badge")),
                Value = Text(c.Dynamic.GetValueOrDefault("value"), 16),
                Image = Text(c.Dynamic.GetValueOrDefault("image"), 80) is { Length: 64 } img ? img : null,
                Pulse = c.Dynamic.GetValueOrDefault("pulse") is { } p && p.Evaluate(_hub.Read, ReadVar) is not Unavailable and var pv && Expr.Truthy(pv) ? true : null,
                Chips = Text(c.Dynamic.GetValueOrDefault("chips"), 120),
            };
        }
        if (_running.Contains(id)) state = state with { Running = true };
        _store.SetKey(id, state);
    }

    /// <summary>Dynamic text: null (use the layout's text) when empty or unavailable.</summary>
    private string? Text(Expr? e, int max = 60)
    {
        if (e == null) return null;
        var v = e.Evaluate(_hub.Read, ReadVar);
        var s = v switch
        {
            null or Unavailable => null,
            double d => d.ToString("0.##", CultureInfo.InvariantCulture),
            bool b => b ? "on" : "off",
            _ => v.ToString(),
        };
        if (string.IsNullOrWhiteSpace(s)) return null;
        return s.Length > max ? s[..(max - 1)] + "…" : s;
    }
}
