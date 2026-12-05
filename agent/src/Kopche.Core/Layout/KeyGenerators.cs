using System.Text.Json.Nodes;

namespace Kopche.Core.Layout;

/// <summary>One key made by a generator: a stable id and the key definition (same shape as a layout key).</summary>
public sealed record GeneratedKey(string Id, JsonObject Def);

/// <summary>
/// Fills a page entry <c>{ "generate": "&lt;name&gt;" }</c> with keys made from a live source, e.g. one key per OBS
/// scene. When the source changes, <see cref="Changed"/> makes the agent rebuild the layout and push it to decks.
/// </summary>
public interface IKeyGenerator
{
    /// <summary>The name used in layouts, e.g. "obs.scenes".</summary>
    string Name { get; }

    /// <summary>Current keys, in display order. <paramref name="template"/> (optional) replaces the built-in look:
    /// the generator then returns <c>{ "template": t, "params": {...} }</c> definitions.</summary>
    IReadOnlyList<GeneratedKey> Keys(string? template);

    event Action? Changed;
}
