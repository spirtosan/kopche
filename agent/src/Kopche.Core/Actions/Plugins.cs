using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Config;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Actions;

/// <summary>
/// What the engine needs to know about an action (docs/plugins.md §1). The full localized manifest with a
/// params schema (for the M7 editor) builds on this.
/// </summary>
public sealed record PluginInfo(
    string Id,
    string Category,
    string Safety = "direct",
    bool EnabledByDefault = true,
    int DefaultTimeoutMs = 5000);

public sealed record StepResult(bool Ok, string? Code = null, string? Message = null)
{
    public static readonly StepResult Success = new(true);
    public static StepResult Fail(string code, string message) => new(false, code, message);
}

public sealed class StepContext
{
    public required string DeviceId { get; init; }
    public required string KeyId { get; init; }
    public string? Locale { get; init; }
    public required ILogger Log { get; init; }
}

/// <summary>One action. Expected failures throw <see cref="ActionException"/> or return <see cref="StepResult.Fail"/>.</summary>
public interface IActionPlugin
{
    PluginInfo Info { get; }
    Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct);
}

/// <summary>All registered actions plus the opt-in rule for risky ones (settings.json plugins.enabled).</summary>
public sealed class PluginRegistry
{
    private readonly Dictionary<string, IActionPlugin> _plugins;
    private readonly AgentOptions _options;

    public PluginRegistry(IEnumerable<IActionPlugin> plugins, AgentOptions options)
    {
        _plugins = plugins.ToDictionary(p => p.Info.Id, StringComparer.Ordinal);
        _options = options;
    }

    public IReadOnlyCollection<IActionPlugin> All => _plugins.Values;

    public IActionPlugin? Get(string id) => _plugins.GetValueOrDefault(id);

    public bool IsEnabled(IActionPlugin p) =>
        _options.PluginsEnabled.TryGetValue(p.Info.Id, out var on) ? on : p.Info.EnabledByDefault;

    /// <summary>M19: an action that exists but is turned off now (risky actions off in the PC settings).</summary>
    public bool IsTurnedOff(string actionId) => Get(actionId) is { } p && !IsEnabled(p);

    /// <summary>M19: the first action of <paramref name="key"/> that is turned off now, or null.</summary>
    public string? TurnedOffIn(Layout.ResolvedKey key, IReadOnlyDictionary<string, JsonObject> recipes) =>
        StepActions.Used(key, recipes).FirstOrDefault(IsTurnedOff);
}

/// <summary>
/// M19: every action a key can run — its tap, on/off and long-press steps, both branches of an "if", and the named
/// recipes it calls (each once). Steps that a plugin works out when pressed (Go live…) are not looked into.
/// </summary>
public static class StepActions
{
    public static IReadOnlyList<string> Used(Layout.ResolvedKey key, IReadOnlyDictionary<string, JsonObject> recipes)
    {
        var found = new List<string>();
        var seenRecipes = new HashSet<string>(StringComparer.Ordinal);
        void Walk(JsonNode? steps, int depth)
        {
            if (steps is not JsonArray list || depth > 8) return;
            foreach (var s in list.OfType<JsonObject>())
            {
                var action = s["do"] is JsonValue v && v.TryGetValue<string>(out var a) ? a : null;
                switch (action)
                {
                    case null: break;
                    case "if": Walk(s["then"], depth + 1); Walk(s["else"], depth + 1); break;
                    case "recipe":
                        if (s["name"] is JsonValue nv && nv.TryGetValue<string>(out var name) && seenRecipes.Add(name) && recipes.TryGetValue(name, out var r))
                        { Walk(r["actions"], depth + 1); Walk(r["on"], depth + 1); Walk(r["off"], depth + 1); }
                        break;
                    default: if (!found.Contains(action)) found.Add(action); break;
                }
            }
        }
        Walk(key.Actions, 0); Walk(key.On, 0); Walk(key.Off, 0); Walk(key.LongPress, 0);
        return found;
    }
}

/// <summary>Reads action parameters from a step object with clear <c>params.invalid</c> errors.</summary>
public static class Param
{
    public static string String(JsonObject step, string name) =>
        OptString(step, name) ?? throw Invalid(name, "is required");

    public static string? OptString(JsonObject step, string name) => step[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonValue v => v.ToJsonString(),
        _ => throw Invalid(name, "must be text"),
    };

    public static bool? OptBool(JsonObject step, string name) => step[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) && bool.TryParse(s, out var b) => b,
        _ => throw Invalid(name, "must be true or false"),
    };

    public static bool Bool(JsonObject step, string name, bool fallback) => OptBool(step, name) ?? fallback;

    public static int? OptInt(JsonObject step, string name) => step[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<int>(out var i) => i,
        JsonValue v when v.TryGetValue<double>(out var d) => (int)Math.Round(d),
        JsonValue v when v.TryGetValue<string>(out var s) && int.TryParse(s, out var i) => i,
        _ => throw Invalid(name, "must be a number"),
    };

    /// <summary>true / false / "toggle" (null when missing).</summary>
    public static bool? Toggle(JsonObject step, string name, out bool isToggle)
    {
        isToggle = false;
        switch (step[name])
        {
            case null: isToggle = true; return null;
            case JsonValue v when v.TryGetValue<bool>(out var b): return b;
            case JsonValue v when v.TryGetValue<string>(out var s) && s == "toggle": isToggle = true; return null;
            case JsonValue v when v.TryGetValue<string>(out var s) && bool.TryParse(s, out var b): return b;
            default: throw Invalid(name, "must be true, false or \"toggle\"");
        }
    }

    public static ActionException Invalid(string name, string problem) => new("params.invalid", $"'{name}' {problem}");

    public static JsonElement ToElement(JsonNode? node) => JsonSerializer.SerializeToElement(node);
}

/// <summary>The languages Kopche speaks (docs/ux.md §9). Anything else falls back to English.</summary>
public static class Lang
{
    public static readonly string[] All = ["en", "bg", "ru"];

    /// <summary>"bg-BG" → "bg"; unknown or missing → "en".</summary>
    public static string Code(string? locale)
    {
        var l = locale?.Split('-', '_')[0].ToLowerInvariant();
        return l != null && All.Contains(l) ? l : "en";
    }

    public static string Pick(string? locale, (string en, string bg, string ru) t) => Code(locale) switch { "bg" => t.bg, "ru" => t.ru, _ => t.en };
}

/// <summary>Short user-facing texts for error codes, in the deck's language.</summary>
public static class ErrorTexts
{
    private static readonly Dictionary<string, (string en, string bg, string ru)> Texts = new()
    {
        ["audio.no-device"] = ("No audio device found", "Няма аудио устройство", "Нет аудиоустройства"),
        ["audio.device-not-found"] = ("Audio device not found", "Аудио устройството не е намерено", "Аудиоустройство не найдено"),
        ["audio.app-not-playing"] = ("That app is not playing sound", "Програмата не възпроизвежда звук", "Эта программа не воспроизводит звук"),
        ["audio.group-not-found"] = ("Unknown app group", "Непозната група програми", "Неизвестная группа программ"),
        ["media.unavailable"] = ("No media player found", "Няма медия плейър", "Медиаплеер не найден"),
        ["obs.not-running"] = ("OBS is not connected", "OBS не е свързан", "OBS не подключён"),
        ["obs.scene-not-found"] = ("OBS scene not found", "Сцената в OBS не е намерена", "Сцена в OBS не найдена"),
        ["obs.not-found"] = ("Not found in OBS", "Не е намерено в OBS", "Не найдено в OBS"),
        ["obs.not-configured"] = ("Not set up in OBS", "Не е настроено в OBS", "Не настроено в OBS"),
        ["obs.wrong-state"] = ("OBS is busy with that already", "OBS вече прави това", "OBS уже делает это"),
        ["obs.request-failed"] = ("OBS refused", "OBS отказа", "OBS отказал"),
        ["obs.role-not-set"] = ("No OBS scene chosen for this", "Не е избрана сцена в OBS за това", "Для этого не выбрана сцена в OBS"),
        ["obs.source-not-set"] = ("No OBS source chosen for this (Edit keys → OBS sources)", "Не е избран източник в OBS за това (Редактиране → OBS източници)", "Для этого не выбран источник в OBS (Редактирование → OBS источники)"),
        ["obs.camera-not-in-scene"] = ("No OBS scene shows the camera", "Никоя сцена в OBS не показва камерата", "Ни одна сцена в OBS не показывает камеру"),
        ["app.not-found"] = ("Program not found", "Програмата не е намерена", "Программа не найдена"),
        ["app.launch-failed"] = ("Could not start the program", "Програмата не може да се пусне", "Не удалось запустить программу"),
        ["app.close-failed"] = ("The program did not close", "Програмата не се затвори", "Программа не закрылась"),
        ["file.not-found"] = ("File not found", "Файлът не е намерен", "Файл не найден"),
        ["url.invalid"] = ("Not a web address", "Невалиден уеб адрес", "Это не веб-адрес"),
        ["plugin.unknown"] = ("Unknown action", "Непознато действие", "Неизвестное действие"),
        ["run.failed"] = ("The command failed", "Командата не успя", "Команда не выполнена"),
        ["http.failed"] = ("Web request failed", "Уеб заявката не успя", "Веб-запрос не удался"),
        ["system.unsupported"] = ("Not supported on this PC", "Не се поддържа на този компютър", "Не поддерживается на этом компьютере"),
        ["system.camera-pc-off"] = ("The camera is off for the whole PC (Windows Settings → Privacy → Camera)", "Камерата е изключена за целия компютър (Настройки на Windows → Поверителност → Камера)", "Камера выключена для всего компьютера (Параметры Windows → Конфиденциальность → Камера)"),
        ["system.camera-failed"] = ("Windows did not switch the camera", "Windows не превключи камерата", "Windows не переключил камеру"),
        ["twitch.not-logged-in"] = ("Log in to Twitch first (PC editor → Settings → Twitch)", "Първо влезте в Twitch (редакторът на компютъра → Настройки → Twitch)", "Сначала войдите в Twitch (редактор на ПК → Настройки → Twitch)"),
        ["twitch.no-client-id"] = ("Set the Twitch Client ID first (PC editor → Settings → Twitch)", "Първо задайте Client ID за Twitch (редакторът на компютъра → Настройки → Twitch)", "Сначала укажите Client ID для Twitch (редактор на ПК → Настройки → Twitch)"),
        ["twitch.category-not-found"] = ("Twitch has no such category: check the name", "Twitch няма такава категория: проверете името", "В Twitch нет такой категории: проверьте название"),
        ["twitch.failed"] = ("Twitch did not take the change (no internet?)", "Twitch не прие промяната (няма интернет?)", "Twitch не принял изменение (нет интернета?)"),
        ["recipe.not-found"] = ("Recipe not found", "Рецептата не е намерена", "Рецепт не найден"),
        ["recipe.too-deep"] = ("Recipes call each other in a loop", "Рецептите се извикват в кръг", "Рецепты вызывают друг друга по кругу"),
        ["nav.not-found"] = ("Page or profile not found", "Страницата или профилът не са намерени", "Страница или вкладка не найдена"),
        ["plugin.disabled"] = ("Turned off in the PC settings", "Изключено в настройките на компютъра", "Выключено в настройках компьютера"),
        ["params.invalid"] = ("Key setup problem", "Грешка в настройката на бутона", "Ошибка в настройке кнопки"),
        ["step.timeout"] = ("Took too long", "Отне твърде дълго", "Заняло слишком много времени"),
        ["internal"] = ("Something went wrong on the PC", "Нещо се обърка на компютъра", "На компьютере что-то пошло не так"),
    };

    /// <summary>"Short text: detail" in the deck's language; the detail stays English (it names files/devices).</summary>
    public static string Format(string code, string detail, string? locale)
    {
        if (!Texts.TryGetValue(code, out var t)) return detail;
        var head = Lang.Pick(locale, t);
        return string.IsNullOrWhiteSpace(detail) || detail == t.en ? head : $"{head}: {detail}";
    }
}

/// <summary>
/// An action that works out, when pressed, the steps to run (Go live: "ending scene, wait 10 s, stop stream"). They run
/// like a recipe's steps: progress on the key, a countdown for waits, a long press cancels. Its
/// <see cref="IActionPlugin.ExecuteAsync"/> is not used by the runner.
/// </summary>
public interface IStepsAction
{
    JsonArray Steps(StepContext ctx, JsonObject step);
}

/// <summary>
/// An action that works while the key is held ("Hold to mute"): the deck sends press <c>down</c> when the finger
/// touches the key and <c>up</c> when it lets go (layout key <c>hold: true</c>). Taps and long presses are not used.
/// </summary>
public interface IHoldAction
{
    Task<StepResult> HoldAsync(StepContext ctx, JsonObject step, bool down, CancellationToken ct);
}

/// <summary>Action ids that are hold actions (registered by their plugins), so layouts can mark those keys <c>hold</c>.</summary>
public static class HoldActions
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Ids = new(StringComparer.Ordinal);
    public static void Register(string id) => Ids[id] = 0;
    public static bool Is(string? id) => id != null && Ids.ContainsKey(id);
}
