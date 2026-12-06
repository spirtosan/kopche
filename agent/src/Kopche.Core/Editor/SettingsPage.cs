using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Config;
using Kopche.Core.Layout;

namespace Kopche.Core.Editor;

/// <summary>
/// The PC editor's "Settings" page ("Settings without Notepad"): risky actions on/off and the language. Every change is
/// written into settings.json with <see cref="SettingsFile.Set"/> (the rest of the file stays exactly as it was), under
/// the same lock as the other editors, and then read back from the file (the same code a restore uses), so what the page
/// shows is what the agent really runs with. Risky switches work at once; the language after "Restart Kopche".
/// </summary>
public sealed class SettingsPage
{
    private readonly AgentOptions _options;
    private readonly PluginRegistry _plugins;
    private readonly ManifestCatalog _manifests;
    private readonly Backup.BackupService? _backups;

    /// <summary>The languages offered (settings.json "language"); "auto" = follow Windows.</summary>
    public static readonly string[] Languages = ["auto", .. Lang.All];

    /// <summary>A risky action was switched on or off here (id, on): the agent tells the decks.</summary>
    public event Action<string, bool>? RiskyChanged;

    public SettingsPage(AgentOptions options, PluginRegistry plugins, Backup.BackupService? backups = null)
    {
        _options = options;
        _plugins = plugins;
        _manifests = new ManifestCatalog(plugins);
        _backups = backups;
    }

    /// <summary>The page's order (the most harmful last); other off-by-default actions follow.</summary>
    private static readonly string[] Order = ["system.sleep", "system.shutdown", "system.restart", "run", "keys.send", "text.type"];

    /// <summary>One line under each switch: what a mistaken tap does.</summary>
    private static readonly Dictionary<string, (string en, string bg, string ru)> Warnings = new()
    {
        ["system.sleep"] = ("A mistaken tap puts the PC to sleep (a game or a call stops).", "Погрешно докосване приспива компютъра (игра или разговор спират).", "Случайное нажатие отправит компьютер в сон (игра или звонок прервутся)."),
        ["system.shutdown"] = ("A mistaken tap turns the PC off; unsaved work is lost.", "Погрешно докосване изключва компютъра; незапазената работа се губи.", "Случайное нажатие выключит компьютер; несохранённая работа пропадёт."),
        ["system.restart"] = ("A mistaken tap restarts the PC; unsaved work is lost.", "Погрешно докосване рестартира компютъра; незапазената работа се губи.", "Случайное нажатие перезагрузит компьютер; несохранённая работа пропадёт."),
        ["run"] = ("A key can run any command on this PC. Use only commands you understand.", "Бутон може да изпълни всяка команда на компютъра. Ползвайте само команди, които разбирате.", "Кнопка может выполнить любую команду на компьютере. Используйте только понятные вам команды."),
        ["keys.send"] = ("A mistaken tap sends keys to the window in front (often the game). Some anti-cheat systems flag this.", "Погрешно докосване изпраща клавиши към прозореца отпред (често играта). Някои анти-чийт системи го засичат.", "Случайное нажатие отправит клавиши в окно на переднем плане (часто в игру). Некоторые античиты это замечают."),
        ["text.type"] = ("A mistaken tap types text into the window in front (a chat, a document).", "Погрешно докосване пише текст в прозореца отпред (чат, документ).", "Случайное нажатие напечатает текст в окно на переднем плане (чат, документ)."),
    };

    /// <summary>The risky actions: those a plugin ships turned off (safety system / focused-window).</summary>
    public IReadOnlyList<IActionPlugin> Risky => _plugins.All.Where(p => !p.Info.EnabledByDefault)
        .OrderBy(p => Array.IndexOf(Order, p.Info.Id) is var i && i >= 0 ? i : Order.Length).ThenBy(p => p.Info.Id, StringComparer.Ordinal).ToList();

    /// <summary>The action's name in the person's language (from its manifest).</summary>
    public string Name(string id, string? locale) => LayoutBuilder.Localize(_manifests.Get(id)?["name"], locale) ?? id;

    public static string Warning(string id, string? locale) => Warnings.TryGetValue(id, out var w) ? Lang.Pick(locale, w) : "";

    /// <summary>What the page draws: each switch as the agent runs it now, the saved and the running language.</summary>
    public JsonObject State(string? locale)
    {
        var saved = SavedLanguage();
        return new JsonObject
        {
            ["risky"] = new JsonArray(Risky.Select(p => (JsonNode)new JsonObject
            {
                ["id"] = p.Info.Id,
                ["name"] = Name(p.Info.Id, locale),
                ["icon"] = _manifests.Get(p.Info.Id)?["icon"]?.DeepClone(),
                ["warning"] = Warning(p.Info.Id, locale),
                ["on"] = _plugins.IsEnabled(p),
            }).ToArray()),
            ["language"] = saved,
            ["languageInUse"] = _options.Language,
            ["restartNeeded"] = saved != _options.Language,
            ["pid"] = Environment.ProcessId,
        };
    }

    /// <summary>settings.json "language" as saved now (what the next start uses).</summary>
    private string SavedLanguage()
    {
        try
        {
            var file = SettingsFile.PathIn(_options.ConfigDir);
            if (!File.Exists(file)) return "auto";
            var o = JsonNode.Parse(Backup.SettingsFiles.StripBom(Backup.SettingsFiles.ReadShared(file)),
                documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return o?["language"] is JsonValue v && v.TryGetValue<string>(out var l) && Languages.Contains(l) ? l : "auto";
        }
        catch (JsonException) { return _options.Language; }
    }

    /// <summary>Turns a risky action on or off in settings.json; it works at once (no restart).</summary>
    public async Task SetRiskyAsync(string id, bool on, string? locale)
    {
        if (Risky.All(p => p.Info.Id != id)) throw new SettingsException("settings.unknown", Lang.Pick(locale, ("No such setting.", "Няма такава настройка.", "Нет такой настройки.")));
        var was = _plugins.Get(id) is { } plugin && _plugins.IsEnabled(plugin);
        await WriteAsync(["plugins", "enabled", id], on, locale);
        _options.ReloadPortableSettings(); // the same code a restore uses: the file is the truth
        var now = _plugins.Get(id) is { } p && _plugins.IsEnabled(p);
        if (now != was) RiskyChanged?.Invoke(id, now);
    }

    /// <summary>Saves the language; it is used after "Restart Kopche".</summary>
    public async Task SetLanguageAsync(string language, string? locale)
    {
        if (!Languages.Contains(language)) throw new SettingsException("settings.unknown", Lang.Pick(locale, ("No such language.", "Няма такъв език.", "Нет такого языка.")));
        await WriteAsync(["language"], language, locale);
    }

    private async Task WriteAsync(string[] path, JsonNode value, string? locale)
    {
        var gate = _backups?.WriteLock;
        if (gate != null) await gate.WaitAsync();
        try
        {
            if (SettingsFile.Check(_options.ConfigDir) is { } problem)
                throw new SettingsException("settings.broken", SettingsFile.WriteProblemText(problem, locale));
            _backups?.Hint("section:settings");
            try { SettingsFile.SetInFile(_options.ConfigDir, path, value); }
            catch (IOException) { throw new SettingsException("settings.write-failed", WriteFailed(locale)); }
            catch (UnauthorizedAccessException) { throw new SettingsException("settings.write-failed", WriteFailed(locale)); }
        }
        finally { gate?.Release(); }
    }

    private static string WriteFailed(string? locale) => Lang.Pick(locale, (
        "Could not save settings.json (is it open in another program, or read-only?). Nothing was changed.",
        "settings.json не може да се запише (отворен ли е в друга програма или е само за четене?). Нищо не е променено.",
        "Не удалось сохранить settings.json (он открыт в другой программе или только для чтения?). Ничего не изменено."));

    /// <summary>The text decks show when a switch changed ("Turned on on the PC: Press keys"), in all three languages.</summary>
    public (string en, string bg, string ru) NoticeText(string id, bool on) => on
        ? ($"Turned on on the PC: {Name(id, "en")}", $"Включено на компютъра: {Name(id, "bg")}", $"Включено на компьютере: {Name(id, "ru")}")
        : ($"Turned off on the PC: {Name(id, "en")}", $"Изключено на компютъра: {Name(id, "bg")}", $"Выключено на компьютере: {Name(id, "ru")}");
}

/// <summary>A change on the Settings page that did not happen, with a message in the person's language.</summary>
public sealed class SettingsException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
