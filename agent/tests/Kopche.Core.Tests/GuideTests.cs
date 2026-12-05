using System.Text.RegularExpressions;
using Kopche.Core.Editor;

namespace Kopche.Core.Tests;

/// <summary>
/// The user guide (docs/guide, M14) stays complete: the same pages in en, bg and ru, every picture and every link
/// to another page or heading exists, and the PC app renders pages with working links.
/// </summary>
public sealed partial class GuideTests
{
    private static readonly string GuideDir = Path.Combine(Schemas.RepoRoot, "docs", "guide");

    private static string[] Pages(string lang) =>
        Directory.GetFiles(Path.Combine(GuideDir, lang), "*.md").Select(Path.GetFileNameWithoutExtension).Order().ToArray()!;

    [Fact]
    public void Every_language_has_the_same_pages_and_pictures()
    {
        var en = Pages("en");
        Assert.Contains("README", en);
        var enImages = Directory.GetFiles(Path.Combine(GuideDir, "en", "img")).Select(Path.GetFileName).Order().ToArray();
        foreach (var lang in GuideWeb.Languages)
        {
            Assert.Equal(en, Pages(lang));
            Assert.Equal(enImages, Directory.GetFiles(Path.Combine(GuideDir, lang, "img")).Select(Path.GetFileName).Order().ToArray());
        }
    }

    [Fact]
    public void Every_picture_and_link_points_somewhere_real()
    {
        var problems = new List<string>();
        foreach (var lang in GuideWeb.Languages)
            foreach (var page in Pages(lang))
            {
                var md = File.ReadAllText(Path.Combine(GuideDir, lang, page + ".md"));
                foreach (Match m in Image().Matches(md))
                    if (!File.Exists(Path.Combine(GuideDir, lang, m.Groups[1].Value)))
                        problems.Add($"{lang}/{page}: missing picture {m.Groups[1].Value}");
                foreach (Match m in PageLink().Matches(md))
                {
                    var target = Path.Combine(GuideDir, lang, m.Groups[1].Value + ".md");
                    if (!File.Exists(target)) { problems.Add($"{lang}/{page}: missing page {m.Groups[1].Value}"); continue; }
                    var anchor = m.Groups[2].Value;
                    if (anchor.Length > 0 && !GuideWeb.Render(lang, m.Groups[1].Value, File.ReadAllText(target)).Contains($"id=\"{anchor}\""))
                        problems.Add($"{lang}/{page}: no heading #{anchor} in {m.Groups[1].Value}");
                }
            }
        Assert.Empty(problems);
    }

    [Fact]
    public void Pages_render_with_links_inside_the_guide()
    {
        var html = GuideWeb.Render("en", "README", "# Hi\n\nSee [install](install.md), [OBS](obs.md#go-live-and-brb) and [home](README.md).\n\n![x](img/a.png)");
        Assert.Contains("<title>Hi — Kopche</title>", html);
        Assert.Contains("href=\"install\"", html);
        Assert.Contains("href=\"obs#go-live-and-brb\"", html);
        Assert.Contains("href=\"./\"", html);
        Assert.Contains("src=\"img/a.png\"", html);
        Assert.Contains("href=\"/guide/bg/\"", html); // language switch
    }

    [Theory]
    [InlineData("bg-BG", "bg")]
    [InlineData("ru", "ru")]
    [InlineData("de-DE", "en")]
    [InlineData(null, "en")]
    public void Guide_language_follows_the_ui_language(string? culture, string lang) => Assert.Equal(lang, GuideWeb.LanguageFor(culture));

    [GeneratedRegex(@"!\[[^\]]*\]\(([^)]+)\)")]
    private static partial Regex Image();

    [GeneratedRegex(@"\]\(([A-Za-z0-9_-]+)\.md(?:#([^)]+))?\)")]
    private static partial Regex PageLink();
}
