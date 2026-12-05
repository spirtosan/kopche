using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Kopche.Core.Editor;

/// <summary>
/// The user guide (M14) on the PC editor's loopback port: <c>/guide/&lt;lang&gt;/&lt;page&gt;</c>. Pages are the
/// Markdown files of docs/guide (shipped next to the exe in <c>guide\</c>), turned into HTML here, so the same files
/// read well on GitHub. Read-only: no secret needed.
/// </summary>
public static partial class GuideWeb
{
    public static readonly string[] Languages = ["en", "bg", "ru"];

    // GitHub-style heading ids (also for Cyrillic headings), so #links work the same here and on GitHub.
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAutoIdentifiers(Markdig.Extensions.AutoIdentifiers.AutoIdentifierOptions.GitHub).UseAdvancedExtensions().Build();

    private static readonly Dictionary<string, (string Title, string Contents, string Other)> Ui = new()
    {
        ["en"] = ("Kopche guide", "Contents", "Other languages"),
        ["bg"] = ("Ръководство за Kopche", "Съдържание", "Други езици"),
        ["ru"] = ("Руководство Kopche", "Содержание", "Другие языки"),
    };

    /// <summary>The guide's language for a UI language ("bg-BG" → bg; anything else → en).</summary>
    public static string LanguageFor(string? culture)
    {
        var two = (culture ?? "").Split('-')[0].ToLowerInvariant();
        return Languages.Contains(two) ? two : "en";
    }

    public static void Map(WebApplication app, Func<HttpContext, bool> isEditorPort, string guideDir)
    {
        bool Allowed(HttpContext ctx) => isEditorPort(ctx) && IPAddress.IsLoopback(ctx.Connection.RemoteIpAddress!);

        app.MapGet("/guide", (HttpContext ctx) => Allowed(ctx) ? Results.Redirect("/guide/en/") : Results.NotFound());
        app.MapGet("/guide/{lang}/{page?}", (HttpContext ctx, string lang, string? page) =>
        {
            if (!Allowed(ctx) || !Languages.Contains(lang)) return Results.NotFound();
            // The start page needs the trailing slash, so links like "install" resolve inside /guide/<lang>/.
            if (string.IsNullOrEmpty(page) && !ctx.Request.Path.Value!.EndsWith('/')) return Results.Redirect($"/guide/{lang}/");
            var name = string.IsNullOrEmpty(page) ? "README" : page;
            if (!SafeName().IsMatch(name)) return Results.NotFound();
            var file = Path.Combine(guideDir, lang, name + ".md");
            if (!File.Exists(file)) return Results.NotFound();
            return Results.Text(Render(lang, name, File.ReadAllText(file)), "text/html; charset=utf-8");
        });
        app.MapGet("/guide/{lang}/img/{file}", (HttpContext ctx, string lang, string file) =>
        {
            if (!Allowed(ctx) || !Languages.Contains(lang) || !SafeName().IsMatch(Path.GetFileNameWithoutExtension(file))) return Results.NotFound();
            var ext = Path.GetExtension(file).ToLowerInvariant();
            var type = ext switch { ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".gif" => "image/gif", _ => null };
            var path = Path.Combine(guideDir, lang, "img", file);
            return type != null && File.Exists(path) ? Results.File(path, type) : Results.NotFound();
        });
    }

    /// <summary>One guide page as a full HTML document. Links to other pages (<c>x.md</c>) become <c>x</c>.</summary>
    public static string Render(string lang, string page, string markdown)
    {
        var body = Markdown.ToHtml(markdown, Pipeline);
        body = MdLink().Replace(body, m => $"href=\"{(m.Groups[1].Value == "README" ? "./" : m.Groups[1].Value)}{m.Groups[2].Value}\"");
        var title = TitleOf().Match(markdown) is { Success: true } t ? t.Groups[1].Value.Trim() : Ui[lang].Title;
        var langs = string.Join(" · ", Languages.Where(l => l != lang).Select(l => $"<a href=\"/guide/{l}/{(page == "README" ? "" : page)}\">{l.ToUpperInvariant()}</a>"));
        var sb = new StringBuilder();
        sb.Append($"<!DOCTYPE html><html lang=\"{lang}\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.Append($"<title>{WebUtility.HtmlEncode(title)} — Kopche</title><style>{Css}</style></head><body>");
        sb.Append($"<header><a class=\"home\" href=\"/guide/{lang}/\">{Ui[lang].Title}</a><span class=\"langs\">{langs}</span></header>");
        sb.Append("<main>").Append(body).Append("</main></body></html>");
        return sb.ToString();
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex SafeName();

    [GeneratedRegex("href=\"([A-Za-z0-9_-]+)\\.md(#[^\"]*)?\"")]
    private static partial Regex MdLink();

    [GeneratedRegex("^# (.+)$", RegexOptions.Multiline)]
    private static partial Regex TitleOf();

    private const string Css = """
        :root { color-scheme: dark; --bg:#0f1115; --surface:#1b1e24; --text:#e8eaed; --muted:#9aa0a6; --amber:#f5a623; }
        body { margin:0; background:var(--bg); color:var(--text); font:17px/1.6 "Segoe UI", system-ui, sans-serif; }
        header { position:sticky; top:0; display:flex; justify-content:space-between; align-items:center; padding:10px 24px;
                 background:var(--surface); border-bottom:1px solid #2a2e36; }
        header a { color:var(--text); text-decoration:none; } .home { font-weight:600; } .langs a { color:var(--muted); margin-left:6px; }
        main { max-width:860px; margin:0 auto; padding:16px 24px 64px; }
        a { color:var(--amber); } h1 { font-size:1.9em; margin-top:.6em; } h2 { margin-top:1.8em; border-bottom:1px solid #2a2e36; }
        img { max-width:100%; border-radius:12px; border:1px solid #2a2e36; margin:8px 0; }
        code, kbd { background:var(--surface); border-radius:6px; padding:1px 6px; font-size:.92em; }
        kbd { border:1px solid #3a3f48; }
        blockquote { margin:16px 0; padding:8px 16px; background:var(--surface); border-left:4px solid var(--amber); border-radius:8px; }
        table { border-collapse:collapse; } td, th { border:1px solid #2a2e36; padding:6px 10px; }
        """;
}
