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
    private readonly IReadOnlyList<State.IAgentStatusPart> _status;
    private readonly StartAtLogin? _autoStart;
    private readonly Network.UsbHelper? _usb;
    private readonly Chat.ChatHub? _chat;
    private readonly Twitch.TwitchService? _twitch;

    /// <summary>The languages offered (settings.json "language"); "auto" = follow Windows.</summary>
    public static readonly string[] Languages = ["auto", .. Lang.All];

    /// <summary>A risky action was switched on or off here (id, on): the agent tells the decks.</summary>
    public event Action<string, bool>? RiskyChanged;

    public SettingsPage(AgentOptions options, PluginRegistry plugins, Backup.BackupService? backups = null,
        IEnumerable<State.IAgentStatusPart>? status = null, StartAtLogin? autoStart = null, Network.UsbHelper? usb = null,
        Chat.ChatHub? chat = null, Twitch.TwitchService? twitch = null)
    {
        _chat = chat;
        _twitch = twitch;
        _usb = usb;
        _options = options;
        _plugins = plugins;
        _manifests = new ManifestCatalog(plugins);
        _backups = backups;
        _status = status?.ToList() ?? [];
        _autoStart = autoStart;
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
        var file = Saved();
        var obs = file?["obs"] as JsonObject;
        var savedPort = file?["port"] is JsonValue pv && pv.TryGetValue<int>(out var sp) ? sp : AgentOptions.DefaultPort;
        return new JsonObject
        {
            // M20: the OBS connection as the agent uses it now (the password itself never leaves the PC's file).
            ["obs"] = new JsonObject
            {
                ["enabled"] = _options.ObsEnabled,
                ["host"] = _options.ObsHost,
                ["port"] = _options.ObsPort,
                ["passwordSet"] = obs?["password"] is JsonValue pw && pw.TryGetValue<string>(out var pass) && pass.Length > 0,
                ["status"] = _status.FirstOrDefault(p => p.Name == "obs")?.Value ?? "disabled",
            },
            // M20: null = this copy of Kopche doesn't manage it (a test or demo run).
            ["startWithWindows"] = _autoStart?.IsOn,
            ["port"] = savedPort,
            // M22: the USB cable helper (adb): off / installed / kopche / downloading / missing.
            ["usb"] = _usb == null ? null : new JsonObject
            {
                ["status"] = _usb.Status,
                ["path"] = _usb.AdbPath,
                ["version"] = _usb.Status == "kopche" ? Network.AdbSetup.Version() : null,
                ["terms"] = Network.AdbSetup.TermsUrl,
            },
            // M27: the chat tab's Twitch channel and whether it is being read now (live / connecting / error / no-channel / off).
            ["chat"] = new JsonObject { ["twitch"] = _options.TwitchChannel ?? "", ["status"] = _chat?.Status ?? "off" },
            // M29: the Twitch login for the stream info keys (this PC only; the tokens never leave it).
            ["twitchApi"] = _twitch == null ? null : new JsonObject
            {
                ["clientId"] = _twitch.ClientId ?? "",
                ["login"] = _twitch.Login,
                ["code"] = _twitch.Pending?.UserCode,
                ["uri"] = _twitch.Pending?.Uri,
                ["error"] = _twitch.LastError,
                ["category"] = _twitch.Info?.GameName,
                ["title"] = _twitch.Info?.Title,
            },
            ["portInUse"] = _options.Port,
            ["portDefault"] = AgentOptions.DefaultPort,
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
            ["restartNeeded"] = saved != _options.Language || savedPort != _options.Port,
            ["pid"] = Environment.ProcessId,
        };
    }

    /// <summary>settings.json as saved now (null when missing or broken).</summary>
    private JsonObject? Saved()
    {
        try
        {
            var file = SettingsFile.PathIn(_options.ConfigDir);
            if (!File.Exists(file)) return null;
            return JsonNode.Parse(Backup.SettingsFiles.StripBom(Backup.SettingsFiles.ReadShared(file)),
                documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// M20: the OBS connection. Any of on/off, host, port, password (empty = keep the saved one; <paramref name="passwordAuto"/>
    /// = forget it and read OBS's own setting on this PC). Works at once: Kopche connects to OBS again.
    /// </summary>
    public async Task SetObsAsync(bool? enabled, string? host, int? port, string? password, bool passwordAuto, string? locale)
    {
        if (host != null)
        {
            host = host.Trim();
            if (host.Length == 0 || host.Length > 253 || host.Any(c => char.IsWhiteSpace(c) || c is '/' or ':' or '\\' or '@'))
                throw new SettingsException("settings.invalid", Lang.Pick(locale, ("Type the PC name or address of OBS, e.g. 127.0.0.1 (this PC).", "Напишете името или адреса на компютъра с OBS, например 127.0.0.1 (този компютър).", "Введите имя или адрес компьютера с OBS, например 127.0.0.1 (этот компьютер).")));
        }
        if (port is < 1 or > 65535)
            throw new SettingsException("settings.invalid", Lang.Pick(locale, ("The OBS port is a number from 1 to 65535 (OBS's own is 4455).", "Портът на OBS е число от 1 до 65535 (на OBS по подразбиране е 4455).", "Порт OBS — число от 1 до 65535 (у OBS по умолчанию 4455).")));
        var changed = new List<string>();
        // Only what really changed is written (a Save with the same host/port leaves the file alone).
        if (enabled != null && enabled != _options.ObsEnabled) { await WriteAsync(["obs", "enabled"], enabled.Value, locale); changed.Add("enabled"); }
        if (host != null && host != _options.ObsHost) { await WriteAsync(["obs", "host"], host, locale); changed.Add("host"); }
        if (port != null && port != _options.ObsPort) { await WriteAsync(["obs", "port"], port.Value, locale); changed.Add("port"); }
        if (passwordAuto) { await WriteAsync(["obs", "password"], null, locale); changed.Add("password"); }
        else if (!string.IsNullOrEmpty(password)) { await WriteAsync(["obs", "password"], password, locale); changed.Add("password"); }
        if (changed.Count > 0) _options.ReloadObsSettings(changed); // the file is the truth; the OBS client connects again
    }

    /// <summary>M20: the same switch as the tray tick "Start with Windows" (both read the same setting).</summary>
    public async Task SetStartWithWindowsAsync(bool on, string? locale)
    {
        if (_autoStart == null)
            throw new SettingsException("settings.unavailable", Lang.Pick(locale, ("This copy of Kopche can't change that (a test run).", "Това копие на Kopche не може да го промени (тестово пускане).", "Эта копия Kopche не может это изменить (тестовый запуск).")));
        var gate = _backups?.WriteLock;
        if (gate != null) await gate.WaitAsync();
        try
        {
            if (SettingsFile.Check(_options.ConfigDir) is { } problem)
                throw new SettingsException("settings.broken", SettingsFile.WriteProblemText(problem, locale));
            try { _autoStart.Set(on); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            { throw new SettingsException("settings.write-failed", WriteFailed(locale)); }
        }
        finally { gate?.Release(); }
    }

    /// <summary>M22: downloads Google's adb (the user agreed on the page) and starts the USB cable route.</summary>
    public async Task SetUpUsbAsync(string? locale)
    {
        if (_usb == null) throw new SettingsException("settings.unavailable", Lang.Pick(locale, ("This copy of Kopche can't change that (a test run).", "Това копие на Kopche не може да го промени (тестово пускане).", "Эта копия Kopche не может это изменить (тестовый запуск).")));
        try { await _usb.SetUpAsync(); }
        catch (Network.AdbSetupException e)
        {
            throw new SettingsException(e.Code, Lang.Pick(locale, (
                $"The USB helper could not be set up: {e.Message} Wi-Fi still works.",
                $"USB помощникът не можа да се настрои: {e.Message} Wi-Fi продължава да работи.",
                $"Не удалось настроить помощник USB: {e.Message} Wi-Fi продолжает работать.")));
        }
    }

    /// <summary>
    /// M27: the Twitch channel the chat tab reads ("" = none). "MyChannel", "@mychannel" and a twitch.tv link all
    /// work. Works at once: the chat tab on every phone follows.
    /// </summary>
    /// <summary>M29: Client ID / log in (shows a code) / log out.</summary>
    public async Task SetTwitchApiAsync(JsonObject o, string? locale)
    {
        var twitch = _twitch ?? throw new SettingsException("settings.invalid", "Twitch is not available here.");
        try
        {
            if (o["clientId"] is JsonValue c && c.TryGetValue<string>(out var id)) twitch.SetClientId(id);
            else if (o["login"] is JsonValue l && l.TryGetValue<bool>(out var login) && login) await twitch.StartLoginAsync(CancellationToken.None);
            else if (o["logout"] is JsonValue x && x.TryGetValue<bool>(out var logout) && logout) twitch.Logout();
            else throw new SettingsException("settings.invalid", "Send {twitchApi:{clientId}}, {twitchApi:{login:true}} or {twitchApi:{logout:true}}.");
        }
        catch (Platform.ActionException e)
        {
            throw new SettingsException(e.Code, Actions.ErrorTexts.Format(e.Code, e.Message, locale));
        }
    }

    public async Task SetTwitchAsync(string text, string? locale)
    {
        var channel = Chat.TwitchIrc.NormalizeChannel(text)
            ?? throw new SettingsException("settings.invalid", Lang.Pick(locale, (
                "Type the Twitch channel's name as in its link: twitch.tv/name (letters, numbers and _).",
                "Напишете името на канала в Twitch както е във връзката: twitch.tv/име (букви, цифри и _).",
                "Введите имя канала Twitch, как в ссылке: twitch.tv/имя (буквы, цифры и _).")));
        if (channel == (_options.TwitchChannel ?? "")) return;
        await WriteAsync(["chat", "twitch"], channel, locale);
        _options.ReloadPortableSettings(); // the file is the truth; the chat hub follows
    }

    /// <summary>M20: the deck port (used from the next start). Paired phones remember the old one.</summary>
    public async Task SetPortAsync(int port, string? locale)
    {
        if (port is < 1024 or > 65535)
            throw new SettingsException("settings.invalid", Lang.Pick(locale, ("The port is a number from 1024 to 65535 (Kopche's own is 48200).", "Портът е число от 1024 до 65535 (на Kopche по подразбиране е 48200).", "Порт — число от 1024 до 65535 (у Kopche по умолчанию 48200).")));
        if (port != _options.Port && !PortFree(port))
            throw new SettingsException("settings.port-busy", Lang.Pick(locale, ($"Another program on this PC uses port {port}. Pick another number.", $"Друга програма на този компютър използва порт {port}. Изберете друго число.", $"Другая программа на этом компьютере использует порт {port}. Выберите другое число.")));
        await WriteAsync(["port"], port, locale);
    }

    /// <summary>No program listens on that port (on any address, loopback included).</summary>
    private static bool PortFree(int port) =>
        !System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port);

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

    private async Task WriteAsync(string[] path, JsonNode? value, string? locale)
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
