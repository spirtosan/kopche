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

    /// <summary>M21: a file opened elsewhere (tray → Import → Add to mine): the editor page asks for it by this token.</summary>
    public static string Offer(ArchiveContents contents)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        _pending = new Pending(token, contents);
        return token;
    }

    private static JsonObject Describe(Pending p, string? locale) => new()
    {
        ["token"] = p.Token, ["text"] = BackupService.Describe(p.Contents, locale), ["points"] = p.Contents.Points.Count, ["converted"] = p.Contents.Converted,
        ["obs"] = ObsBackup.Has(p.Contents),
        ["tabs"] = new JsonArray(BackupService.OfferTabs(p.Contents, locale).Select(t => (JsonNode)new JsonObject
        {
            ["id"] = t.Id, ["name"] = t.Name, ["icon"] = t.Icon,
            ["keys"] = new JsonArray(t.Keys.Select(k => (JsonNode)new JsonObject { ["id"] = k.Id, ["label"] = k.Label, ["icon"] = k.Icon, ["folderKeys"] = k.FolderKeys }).ToArray()),
        }).ToArray()),
    };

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
        g.MapPost("/rename", (HttpRequest req, string? locale) => Try(locale, async () =>
        {
            var body = await Body(req);
            backups.Rename(Id(body), body?["name"]?.GetValue<string>());
            return new JsonObject();
        }));
        g.MapPost("/delete", (HttpRequest req, string? locale) => Try(locale, async () =>
        {
            if (!backups.Delete(Id(await Body(req)))) throw new BackupException("backup.not-found", "This restore point is gone.");
            return new JsonObject();
        }));
        g.MapPost("/restore", (HttpRequest req, string? locale) => Try(locale, async () =>
        {
            var d = await backups.RestoreAsync(Id(await Body(req)), locale);
            return new JsonObject { ["undo"] = d.UndoPointId };
        }));

        // M26: "Include OBS scenes and settings" (this PC only) and putting OBS back from a point / an opened file.
        g.MapPost("/obs", (HttpRequest req, string? locale) => Try(locale, async () =>
        {
            var obs = backups.Obs ?? throw new BackupException("backup.no-obs", "Not available.");
            var body = await Body(req);
            var folder = body?["streamFolder"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(folder) && !Directory.Exists(folder.Trim()))
                throw new BackupException("backup.no-folder", "This folder does not exist.");
            obs.Set(body?["include"]?.GetValue<bool>() == true, folder);
            return ObsState(backups) ?? new JsonObject();
        }));
        g.MapPost("/restore-obs", (HttpRequest req, string? locale) => Try(locale, async () =>
            Restored(backups.RestoreObs(Id(await Body(req))))));
        g.MapPost("/import-obs", (string token, string? locale) => Try(locale, () =>
        {
            if (_pending is not { } p || p.Token != token) throw new BackupException("backup.not-found", "Open the file again.");
            return Task.FromResult(Restored(backups.RestoreObs(p.Contents)));
        }));

        // Export: the zip itself (the page saves it as a download).
        g.MapPost("/export", (bool? points) =>
            Results.File(backups.Export(points == true), "application/zip", BackupService.ExportFileName(DateTimeOffset.Now)));

        // Import in two steps: open (check + "what is inside"), then import (the same file, by token).
        g.MapPost("/open", (HttpRequest req, string? locale) => Try(locale, async () =>
        {
            using var ms = new MemoryStream();
            await req.Body.CopyToAsync(ms);
            if (ms.Length > 256L * 1024 * 1024) throw new BackupException("backup.broken", "The file is too big.");
            var c = BackupService.Open(ms.ToArray());
            Offer(c);
            return Describe(_pending!, locale);
        }));
        // M21: the file the tray opened ("Add to mine").
        g.MapGet("/pending", (string token, string? locale) => Try(locale, () =>
            Task.FromResult(_pending is { } p && p.Token == token ? Describe(p, locale) : throw new BackupException("backup.not-found", "Open the file again."))));
        // M21: "Add to mine": {"tabs": {"<tab id>": ["<key id>", …]}} — the ticked tabs and their ticked keys.
        g.MapPost("/merge", (HttpRequest req, string token, string? locale) => Try(locale, async () =>
        {
            if (_pending is not { } p || p.Token != token) throw new BackupException("backup.not-found", "Open the file again.");
            var body = await Body(req);
            var tabs = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal);
            foreach (var (id, keys) in body?["tabs"] as JsonObject ?? [])
                tabs[id] = (keys as JsonArray ?? []).Select(k => k is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToHashSet(StringComparer.Ordinal);
            if (tabs.Count == 0) throw new BackupException("backup.nothing", "Tick at least one tab.");
            _pending = null;
            var (d, r) = await backups.MergeAsync(p.Contents, new LayoutMerge.Selection(tabs), locale);
            return new JsonObject { ["undo"] = d.UndoPointId, ["tabs"] = new JsonArray(r.AddedTabs.Select(t => (JsonNode)JsonValue.Create(t)).ToArray()), ["keys"] = r.AddedKeys };
        }));
        g.MapPost("/import", (string token, bool? points, string? locale) => Try(locale, async () =>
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
        if (ObsState(backups) is { } obs) o["obs"] = obs;
        if (backups.LastRestore is { } last)
            o["last"] = new JsonObject { ["at"] = last.At.ToString("O"), ["kind"] = last.Kind, ["what"] = last.What, ["undo"] = last.UndoPointId };
        return o;
    }

    /// <summary>M26: the tick, the stream folder, and whether OBS is running now (putting OBS back needs it closed).</summary>
    private static JsonObject? ObsState(BackupService backups) => backups.Obs is not { } obs ? null : new JsonObject
    {
        ["include"] = obs.Current.Include, ["streamFolder"] = obs.Current.StreamFolder, ["running"] = obs.ObsRunning(),
        ["found"] = Directory.Exists(obs.ObsDir),
    };

    private static JsonObject Restored(ObsBackup.Restored r) => new()
    {
        ["config"] = r.Config, ["files"] = r.Files, ["stream"] = r.Stream, ["safetyCopy"] = r.SafetyCopy,
    };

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
