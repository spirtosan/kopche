using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Kopche.Core.Editor;

/// <summary>
/// "Settings" page of the PC editor (local HTTP, same secret as the editor; docs/protocol.md §5.5): risky actions on/off,
/// the language, and "Restart Kopche". Only the PC can change these: a phone has no way to turn a risky action on.
/// </summary>
public static class SettingsWeb
{
    /// <param name="restart">"Restart Kopche": null = on its way; otherwise why not (settings.json has a mistake).</param>
    public static void Map(WebApplication app, Func<HttpContext, bool> isEditorPort, SettingsPage page, Func<string?, string?> restart, string secret)
    {
        bool Authorized(HttpContext ctx) => isEditorPort(ctx) && IPAddress.IsLoopback(ctx.Connection.RemoteIpAddress!) &&
            CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(ctx.Request.Headers[EditorWeb.SecretHeader].ToString()),
                System.Text.Encoding.UTF8.GetBytes(secret));

        var g = app.MapGroup("/edit/api").AddEndpointFilter(async (ctx, next) =>
            Authorized(ctx.HttpContext) ? await next(ctx) : Results.StatusCode(401));

        g.MapGet("/settings", (string? locale) => Json(Ok(page.State(locale))));

        // One change per call: {"risky": {"id": "keys.send", "on": true}} or {"language": "bg"}. The answer is the new state.
        g.MapPost("/settings", async (HttpRequest req, string? locale) =>
        {
            JsonObject? body;
            try { body = await JsonNode.ParseAsync(req.Body) as JsonObject; }
            catch (System.Text.Json.JsonException) { body = null; }
            try
            {
                if (body?["risky"] is JsonObject r && r["id"] is JsonValue id && id.TryGetValue<string>(out var idText) &&
                    r["on"] is JsonValue on && on.TryGetValue<bool>(out var onValue))
                    await page.SetRiskyAsync(idText, onValue, locale);
                else if (body?["language"] is JsonValue l && l.TryGetValue<string>(out var lang))
                    await page.SetLanguageAsync(lang, locale);
                else if (body?["obs"] is JsonObject o)
                    await page.SetObsAsync(Get<bool>(o, "enabled"), Str(o, "host"), Get<int>(o, "port"), Str(o, "password"),
                        Get<bool>(o, "passwordAuto") == true, locale);
                else if (body?["startWithWindows"] is JsonValue sw && sw.TryGetValue<bool>(out var swOn))
                    await page.SetStartWithWindowsAsync(swOn, locale);
                else if (body?["usb"] is JsonValue u && u.TryGetValue<string>(out var usbDo) && usbDo == "setup")
                    await page.SetUpUsbAsync(locale);
                else if (body?["port"] is JsonValue pv && pv.TryGetValue<int>(out var port))
                    await page.SetPortAsync(port, locale);
                else if (body?["chat"] is JsonObject c && c["twitch"] is JsonValue tw && tw.TryGetValue<string>(out var twitch))
                    await page.SetTwitchAsync(twitch, locale);
                else if (body?["twitchApi"] is JsonObject ta)
                    await page.SetTwitchApiAsync(ta, locale);
                else return Json(new JsonObject { ["ok"] = false, ["code"] = "settings.invalid", ["message"] = "Send {risky:{id,on}}, {language}, {obs:{…}}, {startWithWindows}, {port}, {chat:{twitch}}, {twitchApi:{…}} or {usb:\"setup\"}." });
                return Json(Ok(page.State(locale)));
            }
            catch (SettingsException e) { return Json(new JsonObject { ["ok"] = false, ["code"] = e.Code, ["message"] = e.Message }); }
        });

        g.MapPost("/restart", (string? locale) => Json(restart(locale) is { } problem
            ? new JsonObject { ["ok"] = false, ["code"] = "settings.broken", ["message"] = problem }
            : new JsonObject { ["ok"] = true }));
    }

    private static T? Get<T>(JsonObject o, string name) where T : struct => o[name] is JsonValue v && v.TryGetValue<T>(out var x) ? x : null;
    private static string? Str(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static JsonObject Ok(JsonObject o) { o["ok"] = true; return o; }

    private static IResult Json(JsonNode node) => Results.Text(node.ToJsonString(), "application/json; charset=utf-8");
}
