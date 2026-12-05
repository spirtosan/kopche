using System.Text.Json.Nodes;

namespace Kopche.Core.Editor;

/// <summary>
/// A settings section a plugin adds to both editors (M12; the first is OBS's "OBS scenes"). Editors read it with op
/// <c>section</c> and change it with op <c>section-change</c> (<c>change</c> object, section-specific). Throw
/// <see cref="EditException"/> for a change that is refused.
/// </summary>
public interface IEditorSection
{
    /// <summary>"group.name", like option sources (e.g. <c>obs.scenes</c>).</summary>
    string Id { get; }

    JsonObject Get(string? locale, ILayoutStore layout);

    /// <returns>Extra answer data (e.g. the id of a new item), or null.</returns>
    Task<JsonObject?> ChangeAsync(JsonObject change, string? locale, ILayoutStore layout);
}

/// <summary>
/// The layout file (layouts/default.json) for code outside the editor (M12b: OBS scene keys). Changes go through the
/// editor's lock, are written atomically (old version kept as .bak) and reach every deck by the usual reload.
/// </summary>
public interface ILayoutStore
{
    /// <summary>A fresh copy of the file's JSON.</summary>
    JsonObject Read();

    /// <summary>
    /// Runs <paramref name="change"/> on a fresh copy; when it returns true the result is written. Undoable from the PC
    /// editor when <paramref name="undoable"/> (person-made changes; automatic upkeep is not).
    /// </summary>
    Task<bool> EditAsync(string reason, Func<JsonObject, bool> change, bool undoable);
}
