using System.Collections.Concurrent;

namespace Kopche.Core.State;

/// <summary>
/// A source of live state values for one root ("audio", "media", "app", "obs"). Reads come from the real
/// source (truth rule), never from "what Kopche last did".
/// </summary>
public interface IStateProvider
{
    /// <summary>First segment of the state keys this provider owns, e.g. "audio".</summary>
    string Root { get; }

    /// <summary>Is this a valid state key (used to report config errors)? Null = fine, else the reason.</summary>
    string? Check(StateRef r);

    /// <summary>Current value: bool, number, string, null, or <see cref="Unavailable.Value"/>.</summary>
    object? Read(StateRef r);

    /// <summary>Raised (outside any provider lock) when any of this provider's values may have changed.</summary>
    event Action? Changed;
}

/// <summary>Routes state reads to providers and fans their change events out to one <see cref="Changed"/>.</summary>
public sealed class StateHub
{
    private readonly Dictionary<string, IStateProvider> _providers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<StateRef, object?> _overrides = new();

    public event Action? Changed;

    public StateHub(IEnumerable<IStateProvider> providers)
    {
        foreach (var p in providers)
        {
            _providers[p.Root] = p; // a later registration replaces an earlier one (e.g. the OBS plugin replaces the placeholder)
            p.Changed += () => Changed?.Invoke();
        }
    }

    public IReadOnlyCollection<string> Roots => _providers.Keys;

    public string? Check(StateRef r) =>
        _providers.TryGetValue(r.Root, out var p) ? p.Check(r) : $"unknown state key '{r}' (no '{r.Root}' provider)";

    public object? Read(StateRef r)
    {
        if (_overrides.TryGetValue(r, out var o)) return o;
        if (!_providers.TryGetValue(r.Root, out var p)) return Unavailable.Value;
        try { return p.Read(r); }
        catch { return Unavailable.Value; } // a provider failing (device vanished mid-read) = unavailable, never a crash
    }

    // ---------- test endpoint only ----------

    /// <summary>Forces a state value (test endpoint). Real sources are ignored for this key until cleared.</summary>
    public void SetOverride(StateRef r, object? value) { _overrides[r] = value; Changed?.Invoke(); }

    public void ClearOverride(StateRef r) { if (_overrides.TryRemove(r, out _)) Changed?.Invoke(); }

    public void ClearOverrides() { _overrides.Clear(); Changed?.Invoke(); }

    public IReadOnlyDictionary<StateRef, object?> Overrides => _overrides;

    /// <summary>Raises <see cref="Changed"/>, e.g. after an action, so looks are re-read right away.</summary>
    public void Poke() => Changed?.Invoke();
}

/// <summary>One field of the snapshot's <c>agent</c> object (e.g. "obs": "connected"), provided by a plugin.</summary>
public interface IAgentStatusPart
{
    string Name { get; }
    string Value { get; }
    event Action? Changed;
}
