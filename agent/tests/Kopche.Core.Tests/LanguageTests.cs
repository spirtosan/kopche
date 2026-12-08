using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kopche.Core.Actions;
using Kopche.Core.Layout;
using Kopche.Core.Protocol;

namespace Kopche.Core.Tests;

/// <summary>Every language Kopche offers (en, bg, ru) is complete on the PC side too (docs/ux.md §9).</summary>
public class LanguageTests
{
    [Theory]
    [InlineData("ru", "ru")]
    [InlineData("ru-RU", "ru")]
    [InlineData("bg_BG", "bg")]
    [InlineData("EN", "en")]
    [InlineData("fr", "en")]
    [InlineData(null, "en")]
    public void Locale_codes_map_to_a_language(string? locale, string expected) => Assert.Equal(expected, Lang.Code(locale));

    [Fact]
    public void Error_texts_come_in_russian()
    {
        Assert.Equal("OBS не подключён", ErrorTexts.Format("obs.not-running", "", "ru"));
        Assert.Equal("Файл не найден: notes.txt", ErrorTexts.Format("file.not-found", "notes.txt", "ru-RU"));
        Assert.Equal("OBS is not connected", ErrorTexts.Format("obs.not-running", "", "fr"));
    }

    [Fact]
    public void Every_error_text_has_three_different_languages_where_words_differ()
    {
        // Each entry is (en, bg, ru); none may be left empty or copied from English by mistake (names like OBS may repeat).
        var source = File.ReadAllText(Path.Combine(Schemas.RepoRoot, "agent", "src", "Kopche.Core", "Actions", "Plugins.cs"))
                   + File.ReadAllText(Path.Combine(Schemas.RepoRoot, "agent", "src", "Kopche.Core", "Editor", "EditorService.cs"));
        const string Str = @"""((?:[^""\\]|\\.)*)""";
        var entries = Regex.Matches(source, $@"\] = \({Str}, {Str}, {Str}\)");
        Assert.True(entries.Count > 60, $"only {entries.Count} entries found");
        // Same in English and Bulgarian (OBS, PowerShell) may stay the same in Russian too.
        var copied = entries.Where(e => e.Groups[3].Value.Length == 0 || (e.Groups[3].Value == e.Groups[1].Value && e.Groups[2].Value != e.Groups[1].Value))
            .Select(e => e.Groups[1].Value).ToList();
        Assert.Empty(copied);
        Assert.DoesNotMatch(@"\] = \(""[^""]*"", ""[^""]*""\)", source); // a two-language entry left behind
    }

    [Fact]
    public void Templates_are_localized_in_russian()
    {
        var ru = LayoutBuilder.Build(LayoutConfig.Load(Path.Combine(Schemas.RepoRoot, "config-examples")), new Grid(3, 5), "portrait", "ru", 1);
        var mic = ru.Profiles[0].Pages[0].Keys.Single(k => k.Id == "mic");
        Assert.Equal("Микрофон", mic.Label);
        Assert.Equal("Без микрофона", mic.Looks!["on"].Label);
        Assert.Equal("Работа", ru.Profiles[0].Name);
        Assert.Equal("Игры", ru.Profiles[1].Name);
    }

    [Fact]
    public void Every_bulgarian_text_in_the_examples_has_a_russian_one()
    {
        var dir = Path.Combine(Schemas.RepoRoot, "config-examples");
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories))
            Walk(JsonNode.Parse(File.ReadAllText(file)), Path.GetRelativePath(dir, file), missing);
        Assert.Empty(missing);
    }

    private static void Walk(JsonNode? n, string where, List<string> missing)
    {
        switch (n)
        {
            case JsonObject o:
                if (o["bg"] is JsonValue && o["en"] is JsonValue && o["ru"] is not JsonValue) missing.Add($"{where}: {o["en"]}");
                foreach (var (k, v) in o) Walk(v, $"{where}/{k}", missing);
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) Walk(a[i], $"{where}[{i}]", missing);
                break;
        }
    }

    [Fact]
    public void Tray_texts_exist_in_every_language()
    {
        var dir = Path.Combine(Schemas.RepoRoot, "agent", "src", "Kopche.Agent", "Resources");
        string[] Names(string file) => Regex.Matches(File.ReadAllText(Path.Combine(dir, file)), @"<data name=""([^""]+)""").Select(m => m.Groups[1].Value).Order().ToArray();
        var en = Names("Strings.resx");
        Assert.Equal(en, Names("Strings.bg.resx"));
        Assert.Equal(en, Names("Strings.ru.resx"));
    }

    [Fact]
    public void Editor_page_has_every_text_in_every_language()
    {
        var js = File.ReadAllText(Path.Combine(Schemas.RepoRoot, "agent", "src", "Kopche.Core", "EditorPage", "app.js"));
        string[] Keys(string lang)
        {
            var start = js.IndexOf($"\n  {lang}: {{", StringComparison.Ordinal);
            Assert.True(start >= 0, $"no {lang} block");
            var end = js.IndexOf("\n  }", start + 5, StringComparison.Ordinal); // the block's own closing brace (2 spaces in)
            Assert.True(end > start, $"no end of the {lang} block");
            // Without the "  xx: {" label itself.
            var body = Regex.Replace(js[(start + lang.Length + 6)..end], @"""(?:[^""\\]|\\.)*""", "\"\"");
            return Regex.Matches(body, @"([A-Za-z]+):").Select(m => m.Groups[1].Value).Order().ToArray();
        }
        var en = Keys("en");
        Assert.Equal(en, Keys("bg"));
        Assert.Equal(en, Keys("ru"));
    }

    [Fact]
    public void No_garbled_characters_in_texts_people_see()
    {
        // UTF-8 text read as Windows-1252 turns "—" into "â€”" and Cyrillic into "Ð..." (the tray tooltip
        // once read "Kopche â€” No decks connected"). Written as escapes so this file does not match itself.
        string[] garbled = ["â€", "Ã", "Ð", "Ñ"];
        string[] roots = [Path.Combine(Schemas.RepoRoot, "agent", "src"), Path.Combine(Schemas.RepoRoot, "android", "app", "src"),
                          Path.Combine(Schemas.RepoRoot, "docs", "guide")];
        string[] kinds = [".cs", ".resx", ".js", ".html", ".css", ".kt", ".xml", ".md", ".json"];
        var bad = roots.SelectMany(r => Directory.EnumerateFiles(r, "*", SearchOption.AllDirectories))
            .Where(f => kinds.Contains(Path.GetExtension(f)) && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}build{Path.DirectorySeparatorChar}"))
            .Where(f => { var text = File.ReadAllText(f); return garbled.Any(text.Contains); })
            .Select(f => Path.GetRelativePath(Schemas.RepoRoot, f)).ToList();
        Assert.True(bad.Count == 0, "garbled characters in: " + string.Join(", ", bad));
    }
}
