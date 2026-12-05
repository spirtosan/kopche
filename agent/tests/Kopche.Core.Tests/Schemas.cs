using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace Kopche.Core.Tests;

/// <summary>Loads docs/schemas once and validates JSON against them. The docs are the single source of truth.</summary>
public static class Schemas
{
    private const string Base = "https://schemas.kopche.dev/v1/";
    private static readonly Lazy<bool> Loaded = new(LoadAll);

    public static string RepoRoot { get; } = FindRepoRoot();
    public static string SchemaDir => Path.Combine(RepoRoot, "docs", "schemas");

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "docs", "schemas"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo root with docs/schemas not found");
    }

    private static bool LoadAll()
    {
        foreach (var f in Directory.EnumerateFiles(SchemaDir, "*.schema.json", SearchOption.AllDirectories))
            SchemaRegistry.Global.Register(JsonSchema.FromFile(f));
        return true;
    }

    public static JsonSchema Get(string relativeId)
    {
        _ = Loaded.Value;
        return (JsonSchema)SchemaRegistry.Global.Get(new Uri(Base + relativeId));
    }

    /// <summary>Returns null when valid, otherwise a readable list of errors.</summary>
    public static string? Validate(string json, string relativeId)
    {
        var result = Get(relativeId).Evaluate(System.Text.Json.JsonDocument.Parse(json).RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (result.IsValid) return null;
        return System.Text.Json.JsonSerializer.Serialize(result, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Validates a protocol message against its own schema and the message union.</summary>
    public static void AssertValidMessage(string json)
    {
        var type = JsonNode.Parse(json)!["type"]!.GetValue<string>();
        var own = Validate(json, $"{type}.schema.json");
        Assert.True(own == null, $"'{type}' violates its schema:\n{own}\n{json}");
        var union = Validate(json, "message.schema.json");
        Assert.True(union == null, $"'{type}' violates message.schema.json:\n{union}");
    }
}
