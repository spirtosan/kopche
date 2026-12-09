using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kopche.Core.Actions;

/// <summary>
/// The action manifests (docs/plugins.md §1) the editor builds its forms from. Each plugin assembly embeds one
/// <c>manifests.json</c> (<c>{ "manifests": [ … ] }</c>); the catalog finds them through the registered plugins.
/// </summary>
public sealed class ManifestCatalog
{
    private readonly Dictionary<string, JsonObject> _byId = new(StringComparer.Ordinal);

    public ManifestCatalog(PluginRegistry plugins)
        : this(plugins.All.Select(p => p.GetType().Assembly).Distinct()) { }

    public ManifestCatalog(IEnumerable<Assembly> assemblies)
    {
        foreach (var asm in assemblies)
            foreach (var res in asm.GetManifestResourceNames().Where(n => n.EndsWith("manifests.json", StringComparison.Ordinal)))
            {
                using var stream = asm.GetManifestResourceStream(res)!;
                var root = JsonNode.Parse(stream, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })!;
                foreach (var m in root["manifests"]!.AsArray().OfType<JsonObject>())
                    _byId[m["id"]!.GetValue<string>()] = m;
            }
    }

    public IReadOnlyCollection<JsonObject> All => _byId.Values;

    public JsonObject? Get(string id) => _byId.GetValueOrDefault(id);

    /// <summary>The action that does what a ready-made recipe does (manifest <c>replacesTemplate</c>), if any.</summary>
    public JsonObject? ForTemplate(string template) =>
        _byId.Values.FirstOrDefault(m => m["replacesTemplate"]?.GetValue<string>() == template);
}

/// <summary>A dynamic list of choices for a parameter (<c>optionsFrom</c>), e.g. audio devices or OBS scenes.</summary>
public interface IOptionsSource
{
    string Id { get; }
    Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct);
    /// <summary>Sources with names in several languages (OBS scene slots) override this one.</summary>
    Task<IReadOnlyList<OptionItem>> GetAsync(string? locale, CancellationToken ct) => GetAsync(ct);
    /// <summary>
    /// A list too big to send whole (Twitch categories): the editors ask again with what the person typed
    /// (<c>optionsSearch</c> in the manifest). Other sources ignore the text and send their whole list.
    /// </summary>
    Task<IReadOnlyList<OptionItem>> SearchAsync(string? locale, string query, CancellationToken ct) => GetAsync(locale, ct);
}

/// <param name="Value">what goes into the key's config</param>
/// <param name="Label">what the person sees (null = the value)</param>
public sealed record OptionItem(string Value, string? Label = null);
