using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Layout;
using Kopche.Core.Protocol;
using Kopche.Core.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System.Net;

namespace Kopche.Core.Editor;

/// <summary>
/// The PC editor (M8): a web page on the PC's own browser, served on a loopback-only port. It uses the same editor
/// requests as the phone (docs/protocol.md §5.4) through a small local HTTP API (docs/architecture.md §PC editor).
/// Every API call carries a per-run secret (opened from the tray as <c>/edit#&lt;secret&gt;</c>), so other web pages
/// in the browser can't change keys.
/// </summary>
public static class EditorWeb
{
    public const string SecretHeader = "X-Kopche-Editor";

    /// <summary>Page files embedded from EditorPage/ (index.html, app.js, app.css) and the deck's icon font + names.</summary>
    private static readonly Dictionary<string, string> ContentTypes = new()
    {
        ["index.html"] = "text/html; charset=utf-8",
        ["app.js"] = "text/javascript; charset=utf-8",
        ["app.css"] = "text/css; charset=utf-8",
        ["symbols.ttf"] = "font/ttf",
        ["symbols.txt"] = "text/plain; charset=utf-8",
    };

    public static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>A secret handed over by the previous copy ("Restart Kopche"): only one that looks like ours is used.</summary>
    public static string? ValidSecret(string? s) =>
        s is { Length: 32 } && s.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f') ? s : null;

    public static void Map(WebApplication app, Func<HttpContext, bool> isEditorPort, DeckServer server, string secret)
    {
        bool Allowed(HttpContext ctx) => isEditorPort(ctx) && IPAddress.IsLoopback(ctx.Connection.RemoteIpAddress!);
        bool Authorized(HttpContext ctx) => Allowed(ctx) && CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(ctx.Request.Headers[SecretHeader].ToString()),
            System.Text.Encoding.UTF8.GetBytes(secret));

        app.MapGet("/", (HttpContext ctx) => Allowed(ctx) ? Results.Redirect("/edit") : Results.NotFound());
        app.MapGet("/edit", (HttpContext ctx) => Allowed(ctx) ? Asset("index.html") : Results.NotFound());
        app.MapGet("/edit/{file}", (HttpContext ctx, string file) => Allowed(ctx) ? Asset(file) : Results.NotFound());

        // Everything the page draws: the layout as one deck would get it (chosen grid), the decks to pick a grid from,
        // and the layout revision (the page asks again every second and redraws when it changes).
        app.MapGet("/edit/api/state", (HttpContext ctx, string? grid, string? locale, int? since) =>
        {
            if (!Authorized(ctx)) return Results.StatusCode(401);
            var rev = server.LayoutRev;
            var editor = server.Editor;
            var o = new JsonObject { ["rev"] = rev, ["undo"] = editor?.UndoCount ?? 0, ["editor"] = editor != null };
            if (since == rev) return Json(o);
            var devices = new JsonArray();
            foreach (var (d, dg) in server.Registry.All.Where(d => !d.Revoked).Select(d => (d, server.GridOf(d.DeviceId))).Where(x => x.Item2 != null))
                devices.Add(new JsonObject
                {
                    ["deviceId"] = d.DeviceId, ["name"] = d.Name, ["model"] = d.Model,
                    ["grid"] = $"{dg!.Cols}x{dg.Rows}",
                    ["online"] = server.Sessions.Any(s => s.DeviceId == d.DeviceId),
                });
            var g = ParseGrid(grid) ?? server.Registry.All.Where(d => !d.Revoked).Select(d => server.GridOf(d.DeviceId)).FirstOrDefault(x => x != null) ?? new Grid(5, 3);
            var layout = LayoutBuilder.Build(server.Layout, g, g.Cols >= g.Rows ? "landscape" : "portrait", locale, rev);
            o["grid"] = $"{g.Cols}x{g.Rows}";
            o["devices"] = devices;
            o["layout"] = JsonNode.Parse(MessageCodec.Encode(layout));
            return Json(o);
        });

        // One editor request, same JSON as the phone sends over the WebSocket ({"type":"editor","v":1,...}).
        app.MapPost("/edit/api/editor", async (HttpContext ctx, string? locale) =>
        {
            if (!Authorized(ctx)) return Results.StatusCode(401);
            if (server.Editor == null) return Json(Encode(new EditorResultMessage("", false, Error: new EditorError("edit.unavailable", "No editor on this PC"))));
            using var reader = new StreamReader(ctx.Request.Body);
            var body = await reader.ReadToEndAsync();
            if (body.Length > 1024 * 1024) return Results.StatusCode(413);
            Message msg;
            try { msg = MessageCodec.Decode(body); }
            catch (ProtocolException e) { return Json(Encode(new EditorResultMessage("", false, Error: new EditorError("edit.invalid", e.Message)))); }
            if (msg is not EditorMessage m) return Results.BadRequest();
            var result = await server.Editor.HandleAsync(m, server.Layout, locale, ctx.RequestAborted, undoable: true);
            server.Emit("editor", new JsonObject { ["deviceId"] = "pc", ["op"] = m.Op, ["ok"] = result.Ok, ["keyId"] = result.Data?["keyId"]?.DeepClone(), ["error"] = result.Error?.Code });
            return Json(Encode(result));
        });

        app.MapPost("/edit/api/undo", async (HttpContext ctx, string? locale) =>
        {
            if (!Authorized(ctx)) return Results.StatusCode(401);
            if (server.Editor == null) return Results.NotFound();
            var result = await server.Editor.UndoAsync("undo", locale);
            server.Emit("editor", new JsonObject { ["deviceId"] = "pc", ["op"] = "undo", ["ok"] = result.Ok, ["error"] = result.Error?.Code });
            return Json(Encode(result));
        });

        // Key pictures for <img> tags, which can't send a header: the secret comes as ?k=.
        app.MapGet("/edit/img/{hash}", (HttpContext ctx, string hash, string? k) =>
        {
            if (!Allowed(ctx) || k == null || !CryptographicOperations.FixedTimeEquals(
                    System.Text.Encoding.UTF8.GetBytes(k), System.Text.Encoding.UTF8.GetBytes(secret))) return Results.StatusCode(401);
            var path = server.Editor?.ImagePath(hash);
            if (path == null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            return Results.File(path, path.EndsWith(".png") ? "image/png" : "image/jpeg");
        });
    }

    internal static Grid? ParseGrid(string? s)
    {
        if (s == null) return null;
        var parts = s.Split('x');
        return parts.Length == 2 && int.TryParse(parts[0], out var c) && int.TryParse(parts[1], out var r) && c is >= 1 and <= 12 && r is >= 1 and <= 12
            ? new Grid(c, r) : null;
    }

    private static JsonNode Encode(Message m) => JsonNode.Parse(MessageCodec.Encode(m))!;

    private static IResult Json(JsonNode node) => Results.Text(node.ToJsonString(), "application/json; charset=utf-8");

    private static IResult Asset(string file)
    {
        if (!ContentTypes.TryGetValue(file, out var type)) return Results.NotFound();
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("EditorPage/" + file);
        if (stream == null) return Results.NotFound();
        return Results.Stream(stream, type);
    }
}
