using System.Text.Json;
using Kopche.Core.Protocol;

namespace Kopche.Core.State;

/// <summary>
/// Current key states and variables, with a global sequence number (docs/protocol.md §4).
/// M1: looks are set directly (test endpoint). From M3 they are derived from real state providers.
/// </summary>
public sealed class StateStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, KeyState> _keys = new();
    private readonly Dictionary<string, JsonElement?> _vars = new();
    private long _seq;

    /// <summary>Raised inside the lock after every change, with the update to broadcast.</summary>
    public event Action<StateUpdateMessage>? Changed;

    public long Seq { get { lock (_gate) return _seq; } }

    /// <summary>Makes sure every key id has a state (default look "off").</summary>
    public void EnsureKeys(IEnumerable<string> keyIds)
    {
        lock (_gate)
            foreach (var id in keyIds)
                _keys.TryAdd(id, new KeyState { Look = "off" });
    }

    public StateSnapshotMessage Snapshot(AgentStatus? agent = null)
    {
        lock (_gate)
            return new StateSnapshotMessage(_seq, new Dictionary<string, KeyState>(_keys), new Dictionary<string, JsonElement?>(_vars), agent);
    }

    public KeyState? Get(string keyId)
    {
        lock (_gate) return _keys.GetValueOrDefault(keyId);
    }

    /// <summary>Sets one key's state. No-op (no seq bump) if nothing changed.</summary>
    public bool SetKey(string keyId, KeyState state)
    {
        StateUpdateMessage update;
        lock (_gate)
        {
            if (_keys.TryGetValue(keyId, out var old) && old == state) return false;
            _keys[keyId] = state;
            _seq++;
            update = new StateUpdateMessage(_seq, new Dictionary<string, KeyState?> { [keyId] = state });
            Changed?.Invoke(update); // inside the lock so updates are broadcast in seq order (handlers must not block)
        }
        return true;
    }

    public bool SetVar(string name, JsonElement? value)
    {
        StateUpdateMessage update;
        lock (_gate)
        {
            if (_vars.TryGetValue(name, out var old) && JsonEquals(old, value)) return false;
            _vars[name] = value;
            _seq++;
            update = new StateUpdateMessage(_seq, Vars: new Dictionary<string, JsonElement?> { [name] = value });
            Changed?.Invoke(update);
        }
        return true;
    }

    private static bool JsonEquals(JsonElement? a, JsonElement? b) =>
        a is null ? b is null : b is not null && a.Value.GetRawText() == b.Value.GetRawText();
}
