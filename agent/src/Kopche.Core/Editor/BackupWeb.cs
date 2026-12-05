using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Kopche.Core.Backup;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Kopche.Core.Editor;

/// <summary>
/// "Restore points" page of the PC editor (local HTTP, same secret as the editor; docs/protocol.md §5.5):
/// the list, save, rename, delete, restore (and undo it), export and import.
/// </summary>
public static class BackupWeb
{
    private sealed record Pending(string Token, ArchiveContents Contents);
    private static Pending? _pending;

    public static void Map(WebApplication app, Func<HttpContext, bool> isEditorPort, BackupService backups, string secret)
    {
        bool Authorized(HttpContext ctx) => isEditorPort(ctx) && IPAddress.IsLoopback(ctx.Connection.RemoteIpAddress!) &&
            CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(ctx.Request.Headers[EditorWeb.SecretHeader].ToString()),
                System.Text.Encoding.UTF8.GetBytes(secret));

        var g = app.MapGroup("/edit/api/backups").AddEndpointFilter(async (ctx, next) =>
            Authorized(ctx.HttpContext) ? await next(ctx) : Results.StatusCode(401));

        g.MapGet("", (string? locale) => Json(State(backups, locale)));

        g.MapPost("/save", async (HttpRequest req, string? locale) =>
        {
            var body = await Body(req);
            var p = await backups.SaveNowAsync(body?["name"]?.GetValue<string>());
            return Json(new JsonObject { ["ok"] = true, ["id"] = p.Id, ["label"] = BackupService.Label(p.Manifest, locale) });
        });
        g.MapPost("/rename", async (HttpRequest req, string? locale) => Try(locale, async () =>
        {
            var body = await Body(req);
            backups.Rename(Id(body), body?["name"]?.GetValue<string>());
            return new JsonObject();
        }));
        g.MapPost("/delete", async (HttpRequest req, string? locale) => Try(locale, async () =>
        {
            if (!backups.Delete(Id(await Body(req)))) throw new BackupException("backup.not-found", "This restore point is gone.");
            return new JsonObject();
        }));
        g.MapPost("/restore", async (HttpRequest req, string? locale) => Try(locale, async () =>
        {
            var d = await backups.RestoreAsync(Id(await Body(req)), locale);
            return new JsonObject { ["undo"] = d.UndoPointId };
        }));

        // Export: the zip itself (the page saves it as a download).
        g.MapPost("/export", (bool? points) =>
            Results.File(backups.Export(points == true), "application/zip", BackupService.ExportFileName(DateTimeOffset.Now)));

        // Import in two steps: open (check + "what is inside"), then import (the same file, by token).
        g.MapPost("/open", async (HttpRequest req, string? locale) => Try(locale, async () =>
        {
            using var ms = new MemoryStream();
            await req.Body.CopyToAsync(ms);
            if (ms.Length > 256L * 1024 * 1024) throw new BackupException("backup.broken", "The file is too big.");
            var c = BackupService.Open(ms.ToArray());
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
            _pending = new Pending(token, c);
            return new JsonObject { ["token"] = token, ["text"] = BackupService.Describe(c, locale), ["points"] = c.Points.Count, ["converted"] = c.Converted };
        }));
        g.MapPost("/import", async (string token, bool? points, string? locale) => Try(locale, async () =>
        {
            if (_pending is not { } p || p.Token != token) throw new BackupException("backup.not-found", "Open the file again.");
            _pending = null;
            var d = await backups.ImportAsync(p.Contents, importPoints: points != false);
            return new JsonObject { ["undo"] = d.UndoPointId };
        }));
    }

    internal static JsonObject State(BackupService backups, string? locale)
    {
        var o = new JsonObject { ["points"] = backups.List(locale) };
        if (backups.LastRestore is { } last)
            o["last"] = new JsonObject { ["at"] = last.At.ToString("O"), ["kind"] = last.Kind, ["what"] = last.What, ["undo"] = last.UndoPointId };
        return o;
    }

    private static string Id(JsonObject? body) =>
        body?["id"]?.GetValue<string>() is { } id && RestorePointStore.ValidId(id) ? id : throw new BackupException("backup.not-found", "No such restore point.");

    private static async Task<JsonObject?> Body(HttpRequest req)
    {
        try { return await JsonNode.ParseAsync(req.Body) as JsonObject; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static async Task<IResult> Try(string? locale, Func<Task<JsonObject>> work)
    {
        try
        {
            var o = await work();
            o["ok"] = true;
            return Json(o);
        }
        catch (BackupException e) { return Json(new JsonObject { ["ok"] = false, ["code"] = e.Code, ["message"] = BackupService.ErrorText(e, locale) }); }
    }

    private static IResult Json(JsonNode node) => Results.Text(node.ToJsonString(), "application/json; charset=utf-8");
}
