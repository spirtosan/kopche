using System.Collections.Concurrent;
using System.Text.Json;

namespace Kopche.Core.State;

/// <summary>
/// Recipe variables (<c>remember</c> → <c>$name</c>), global to the agent, in memory until restart (docs/recipes.md §4.2).
/// Changes are pushed to decks in <c>vars</c> and make key looks re-evaluate (a key's state may use <c>$name</c>).
/// </summary>
public sealed class VarStore(StateStore store, StateHub hub)
{
    private readonly ConcurrentDictionary<string, object?> _vars = new(StringComparer.Ordinal);

    public object? Get(string name) => _vars.TryGetValue(name, out var v) ? v : null;

    public bool Has(string name) => _vars.ContainsKey(name);

    public IReadOnlyDictionary<string, object?> All => _vars;

    public void Set(string name, object? value)
    {
        if (value is Unavailable) value = null;
        _vars[name] = value;
        store.SetVar(name, JsonSerializer.SerializeToElement(value));
        hub.Poke();
    }

    /// <summary>Text form used when <c>$name</c> appears inside a string parameter.</summary>
    public static string Text(object? v) => v switch
    {
        null => "",
        bool b => b ? "true" : "false",
        double d => d.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };
}
