using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Config;
using Kopche.Core.Layout;
using Kopche.Core.Platform;
using Kopche.Core.Protocol;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Editor;

/// <summary>
/// Answers the deck's editor (docs/protocol.md §5.4): the action catalog, choice lists, a key's current setup,
/// and changes to the layout file. A change is written to <c>layouts/default.json</c> (previous version kept as
/// <c>default.json.bak</c>); the config watcher then reloads it and every deck gets the new layout.
/// </summary>
public sealed class EditorService : ILayoutStore
{
    public const int MaxImageBytes = 512 * 1024;

    private readonly PluginRegistry _plugins;
    private readonly Dictionary<string, IOptionsSource> _sources;
    private readonly AgentOptions _options;
    private readonly ILogger _log;
    private readonly SemaphoreSlim _write;
    private readonly Backup.BackupService? _backups;

    public ManifestCatalog Catalog { get; }
    private readonly Dictionary<string, IEditorSection> _sections;

    public EditorService(PluginRegistry plugins, IEnumerable<IOptionsSource> sources, AgentOptions options, ILogger<EditorService> log,
        IEnumerable<IEditorSection>? sections = null, Backup.BackupService? backups = null)
    {
        // One lock for every settings write: the editors, the OBS sections and restore / import (Backup).
        _backups = backups;
        _write = backups?.WriteLock ?? new SemaphoreSlim(1, 1);
        _plugins = plugins;
        // Same id twice (a platform list and a built-in fallback): the first registered wins.
        _sources = sources.GroupBy(s => s.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        _options = options;
        // M34: "which app opens which tab" is always there (plugins add the OBS sections).
        _sections = (sections ?? []).Append(new TabAppsSection()).GroupBy(s => s.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        _log = log;
        Catalog = new ManifestCatalog(plugins);
    }

    public string LayoutFile => Path.Combine(_options.ConfigDir, "layouts", "default.json");
    public string ImagesDir => Path.Combine(_options.ConfigDir, "images");

    /// <param name="undoable">The PC editor's changes can be undone (<see cref="UndoAsync"/>); the phone's can't.</param>
    public async Task<EditorResultMessage> HandleAsync(EditorMessage m, LayoutConfig layout, string? locale, CancellationToken ct = default, bool undoable = false)
    {
        try
        {
            var data = m.Op switch
            {
                "catalog" => BuildCatalog(locale),
                "options" => await OptionsAsync(m.Source ?? throw Missing("source"), m.Query, locale, ct),
                "section" => Section(m.Source).Get(locale, this),
                "section-change" => await SectionChange(m, locale),
                "restore-point" => await SaveRestorePointAsync(m.Name, locale),
                "key" => KeyDetail(m.KeyId ?? throw Missing("keyId"), layout, locale),
                "add" or "update" or "delete" or "move" or "profile-add" or "profile-update" or "profile-delete"
                    or "page-add" or "page-update" or "page-delete" or "folder-add" or "paste" => await ChangeAsync(m, layout, locale, undoable),
                "image" => await SaveImageAsync(m.Data ?? throw Missing("data")),
                _ => throw new EditException("edit.unknown-op", $"'{m.Op}'"),
            };
            return new EditorResultMessage(m.Id, true, data);
        }
        catch (Exception e) when (e is EditException or ActionException)
        {
            var code = e is EditException ee ? ee.Code : ((ActionException)e).Code;
            _log.LogInformation("Editor {Op} refused: {Code} {Msg}", m.Op, code, e.Message);
            return new EditorResultMessage(m.Id, false, Error: new EditorError(code, Texts(code, e.Message, locale)));
        }
        catch (Exception e)
        {
            _log.LogWarning(e, "Editor {Op} failed", m.Op);
            return new EditorResultMessage(m.Id, false, Error: new EditorError("internal", Texts("internal", e.Message, locale)));
        }
    }

    private static EditException Missing(string field) => new("edit.invalid", $"'{field}' is missing");

    // ---------- catalog ----------

    private static readonly Dictionary<string, (string en, string bg, string ru)> CategoryNames = new()
    {
        ["audio"] = ("Sound", "Звук", "Звук"), ["media"] = ("Music and video", "Музика и видео", "Музыка и видео"), ["app"] = ("Programs and files", "Програми и файлове", "Программы и файлы"),
        ["web"] = ("Web", "Уеб", "Веб"), ["obs"] = ("OBS", "OBS", "OBS"), ["system"] = ("PC", "Компютър", "Компьютер"), ["input"] = ("Keyboard and clipboard", "Клавиатура и копиране", "Клавиатура и буфер обмена"),
        ["net"] = ("Network", "Мрежа", "Сеть"), ["twitch"] = ("Twitch", "Twitch", "Twitch"),
        ["tile"] = ("Live tiles", "Живи плочки", "Живые плитки"),
    };

    private static readonly string[] CategoryOrder = ["audio", "media", "obs", "twitch", "tile", "app", "web", "system", "input", "net"];

    /// <summary>Generic names for choice values (a manifest's own titles name the field).</summary>
    private static readonly Dictionary<string, (string en, string bg, string ru)> ChoiceNames = new()
    {
        ["toggle"] = ("Switch", "Превключете", "Переключить"), ["true"] = ("Yes", "Да", "Да"), ["false"] = ("No", "Не", "Нет"),
        ["start"] = ("Start", "Започнете", "Начать"), ["stop"] = ("Stop", "Спрете", "Остановить"), ["pause"] = ("Pause", "Пауза", "Пауза"), ["resume"] = ("Resume", "Продължете", "Продолжить"),
        ["output"] = ("Speakers / headphones", "Говорители / слушалки", "Колонки / наушники"), ["input"] = ("Microphone", "Микрофон", "Микрофон"),
        ["normal"] = ("Normal", "Нормален", "Обычное"), ["minimized"] = ("Minimized", "Минимизиран", "Свёрнутое"), ["hidden"] = ("Hidden", "Скрит", "Скрытое"),
        ["snip"] = ("Choose an area", "Избор на област", "Выбрать область"), ["file"] = ("Whole screen to a file", "Целия екран във файл", "Весь экран в файл"),
        ["cpu"] = ("CPU load", "Натоварване на процесора", "Загрузка процессора"), ["ram"] = ("Memory in use", "Заета памет", "Занятая память"),
        ["gpu"] = ("GPU load", "Натоварване на видеокартата", "Загрузка видеокарты"), ["gpu-temp"] = ("GPU temperature", "Температура на видеокартата", "Температура видеокарты"),
        ["cpu-temp"] = ("CPU temperature", "Температура на процесора", "Температура процессора"),
        ["reset"] = ("Reset", "Отначало", "Сброс"), ["add"] = ("Add", "Добавете", "Прибавить"),
        ["time"] = ("Time (24 h)", "Час (24 ч)", "Время (24 ч)"), ["time12"] = ("Time (12 h)", "Час (12 ч)", "Время (12 ч)"), ["date"] = ("Date", "Дата", "Дата"),
        ["cmd"] = ("Command prompt", "Команден ред", "Командная строка"), ["powershell"] = ("PowerShell", "PowerShell", "PowerShell"),
    };

    private static string L(JsonNode? localized, string? locale) => LayoutBuilder.Localize(localized, locale) ?? "";

    internal JsonObject BuildCatalog(string? locale)
    {
        var actions = new JsonArray();
        var registered = _plugins.All.ToDictionary(p => p.Info.Id);
        foreach (var m in Catalog.All
                     .Where(m => registered.ContainsKey(m["id"]!.GetValue<string>()))
                     .OrderBy(m => Array.IndexOf(CategoryOrder, m["category"]!.GetValue<string>()) is var i && i < 0 ? 99 : i))
        {
            var id = m["id"]!.GetValue<string>();
            var ps = new JsonArray();
            var required = (m["params"]?["required"] as JsonArray ?? []).Select(r => r!.GetValue<string>()).ToHashSet();
            foreach (var (name, pn) in m["params"]?["properties"] as JsonObject ?? [])
            {
                if (pn is not JsonObject p) continue;
                var field = new JsonObject
                {
                    ["name"] = name,
                    ["title"] = L(p["title"], locale) is { Length: > 0 } t ? t : name,
                    ["kind"] = p["enum"] != null ? "choice" : p["type"]?.GetValue<string>() ?? "string",
                    ["required"] = required.Contains(name),
                };
                if (p["default"] is { } d) field["default"] = d.DeepClone();
                if (p["optionsFrom"] is { } of) field["optionsFrom"] = of.DeepClone();
                if (p["optionsSearch"] is JsonValue sv && sv.TryGetValue<bool>(out var search) && search) field["search"] = true;
                if (p["format"] is { } f) field["format"] = f.DeepClone();
                if (p["minimum"] is { } min) field["min"] = min.DeepClone();
                if (p["maximum"] is { } max) field["max"] = max.DeepClone();
                if (p["examples"] is JsonArray { Count: > 0 } ex) field["hint"] = ex[0]!.ToString();
                if (p["enum"] is JsonArray choices)
                    field["choices"] = new JsonArray(choices.Select(c =>
                    {
                        var key = c is JsonValue v && v.TryGetValue<bool>(out var b) ? (b ? "true" : "false") : c!.ToString();
                        var label = ChoiceNames.TryGetValue(key, out var n) ? Lang.Pick(locale, n) : key;
                        return (JsonNode)new JsonObject { ["value"] = c!.DeepClone(), ["label"] = label };
                    }).ToArray());
                ps.Add(field);
            }
            var plugin = registered[id];
            var cat = m["category"]!.GetValue<string>();
            actions.Add(new JsonObject
            {
                ["id"] = id,
                ["name"] = L(m["name"], locale),
                ["description"] = m["description"] != null ? L(m["description"], locale) : null,
                ["icon"] = m["icon"]?.DeepClone(),
                ["category"] = cat,
                ["categoryName"] = CategoryNames.TryGetValue(cat, out var cn) ? Lang.Pick(locale, cn) : cat,
                ["enabled"] = _plugins.IsEnabled(plugin),
                ["safety"] = m["safety"]?.DeepClone(),
                ["stateful"] = m["suggestedState"] != null,
                ["params"] = ps,
            });
        }
        return new JsonObject { ["actions"] = actions };
    }

    private async Task<JsonObject> SectionChange(EditorMessage m, string? locale)
    {
        var section = Section(m.Source);
        _backups?.Hint("section:" + section.Id);
        return await section.ChangeAsync(m.Change ?? throw Missing("change"), locale, this) ?? new JsonObject();
    }

    /// <summary>"Save restore point" from an editor (phone Settings, PC editor): <c>name</c> optional.</summary>
    private async Task<JsonObject> SaveRestorePointAsync(string? name, string? locale)
    {
        if (_backups == null) throw new EditException("edit.unavailable", "no restore points on this PC");
        var p = await _backups.SaveNowAsync(name);
        return new JsonObject { ["id"] = p.Id, ["label"] = Backup.BackupService.Label(p.Manifest, locale) };
    }

    private IEditorSection Section(string? id) =>
        _sections.TryGetValue(id ?? throw Missing("source"), out var s) ? s : throw new EditException("edit.not-found", $"section '{id}'");

    private async Task<JsonObject> OptionsAsync(string source, string? query, string? locale, CancellationToken ct)
    {
        if (!_sources.TryGetValue(source, out var s)) throw new EditException("edit.not-found", $"choices '{source}'");
        var items = string.IsNullOrWhiteSpace(query) ? await s.GetAsync(locale, ct) : await s.SearchAsync(locale, query.Trim(), ct);
        return new JsonObject
        {
            ["source"] = source,
            ["options"] = new JsonArray(items.Select(i => (JsonNode)new JsonObject { ["value"] = i.Value, ["label"] = i.Label ?? i.Value }).ToArray()),
        };
    }

    // ---------- one key ----------

    internal JsonObject KeyDetail(string keyId, LayoutConfig layout, string? locale)
    {
        var root = ReadLayout();
        var def = (root["keys"] as JsonObject)?[keyId] as JsonObject;
        var kind = LayoutEditor.Kind(def, Catalog);
        layout.Keys.TryGetValue(keyId, out var k);
        var looks = k?.Looks;
        var o = new JsonObject
        {
            ["keyId"] = keyId,
            ["kind"] = kind,
            ["label"] = LayoutBuilder.Localize(k?.Label, locale),
            ["shortLabel"] = LayoutBuilder.Localize(k?.ShortLabel, locale),
            ["icon"] = k?.Icon,
            ["color"] = looks?["off"]?["color"]?.GetValue<string>(),
            ["onColor"] = looks?["on"]?["color"]?.GetValue<string>() ?? (k?.State != null ? LayoutBuilder.DefaultOnColor(k.State) : null),
            ["stateful"] = k?.State != null,
        };
        if (kind == "simple" && k?.Actions is { Count: 1 } a && a[0] is JsonObject step) o["action"] = step.DeepClone();
        else if (kind == "simple" && def != null && LayoutEditor.ReplacedTemplate(def, Catalog) is { } replaced)
            o["action"] = new JsonObject { ["do"] = replaced["id"]!.GetValue<string>() }; // an old go-live / brb key: its settings are the defaults
        // M13: the whole step list (a ready-made key's steps as they run) when a form may change it.
        if (LayoutEditor.StepsEditable(def, k, Catalog)) o["steps"] = LayoutEditor.StepsOf(def!, k);
        if (kind == "template") o["template"] = def!["template"]!.DeepClone();
        if (kind == "folder") o["folder"] = def!["folder"]!.DeepClone();
        return o;
    }

    // ---------- changes ----------

    private async Task<JsonObject> ChangeAsync(EditorMessage m, LayoutConfig layout, string? locale, bool undoable)
    {
        await _write.WaitAsync();
        try
        {
            var before = File.ReadAllText(LayoutFile);
            var root = ReadLayout(before);
            string? keyId = m.KeyId;
            _backups?.Hint(TabHint(root, m.ProfileId, locale));
            var result = new JsonObject();
            switch (m.Op)
            {
                case "add":
                {
                    var def = new JsonObject();
                    var form = m.Key ?? new EditKey();
                    LayoutEditor.Apply(def, form with { Label = form.Label ?? "", Icon = form.Icon ?? "" }, null, locale, Catalog);
                    if (def["label"] == null && def["icon"] == null && def["actions"] == null)
                        throw new EditException("edit.invalid", "give the key a name, an icon or an action");
                    keyId = LayoutEditor.Add(root, LayoutEditor.Container(root, m.ProfileId, m.PageId, m.FolderId), def);
                    break;
                }
                case "update":
                {
                    if (keyId == null) throw Missing("keyId");
                    if ((root["keys"] as JsonObject)?[keyId] is not JsonObject def)
                        throw new EditException("edit.read-only", "keys made from OBS scenes change in OBS");
                    layout.Keys.TryGetValue(keyId, out var current);
                    LayoutEditor.Apply(def, m.Key ?? new EditKey(), current, locale, Catalog);
                    LayoutEditor.RenameFolderOf(root, def, m.Key?.Label);
                    break;
                }
                case "delete":
                    if (keyId == null) throw Missing("keyId");
                    if ((root["keys"] as JsonObject)?[keyId] == null)
                        throw new EditException("edit.read-only", "keys made from OBS scenes change in OBS");
                    LayoutEditor.Delete(root, LayoutEditor.Container(root, m.ProfileId, m.PageId, m.FolderId), keyId);
                    break;
                case "move":
                    if (keyId == null) throw Missing("keyId");
                    if (m.ToProfileId != null)
                        LayoutEditor.MoveToContainer(root, LayoutEditor.Container(root, m.ProfileId, m.PageId, m.FolderId), keyId,
                            m.ToProfileId, m.ToPageId, m.ToFolderId, m.ProfileId);
                    else LayoutEditor.Move(LayoutEditor.Container(root, m.ProfileId, m.PageId, m.FolderId), keyId, m.ToKeyId);
                    break;
                case "profile-add":
                    result["profileId"] = LayoutEditor.AddProfile(root, m.Name, m.Icon, m.Kind);
                    break;
                case "profile-update":
                    LayoutEditor.UpdateProfile(root, m.ProfileId, m.Name, m.Icon, m.Index);
                    break;
                case "profile-delete":
                    LayoutEditor.DeleteProfile(root, m.ProfileId);
                    break;
                case "page-add":
                    result["pageId"] = LayoutEditor.AddPage(root, m.ProfileId, m.Name);
                    break;
                case "page-update":
                    LayoutEditor.UpdatePage(root, m.ProfileId, m.PageId, m.Name, m.Index);
                    break;
                case "page-delete":
                    LayoutEditor.DeletePage(root, m.ProfileId, m.PageId);
                    break;
                case "paste":
                    if (keyId == null) throw Missing("keyId");
                    keyId = LayoutEditor.Copy(root, keyId, m.ProfileId, LayoutEditor.Container(root, m.ProfileId, m.PageId, m.FolderId));
                    break;
                case "folder-add":
                {
                    var (folderId, folderKey) = LayoutEditor.AddFolder(root, m.ProfileId, LayoutEditor.Container(root, m.ProfileId, m.PageId, m.FolderId), m.Name, m.Icon);
                    result["folderId"] = folderId;
                    keyId = folderKey;
                    break;
                }
            }
            var after = WriteLayout(root);
            if (undoable)
            {
                _undo.Push((before, after, m.Op));
                if (_undo.Count > MaxUndo) TrimUndo();
            }
            _log.LogInformation("Editor: {Op} {Key} on {Profile}/{Page}", m.Op, keyId, m.ProfileId, m.FolderId ?? m.PageId);
            result["keyId"] = keyId;
            return result;
        }
        finally { _write.Release(); }
    }

    /// <summary>"tab:Gaming" for the restore point label (the tab being changed).</summary>
    private static string? TabHint(JsonObject root, string? profileId, string? locale)
    {
        if (profileId == null) return null;
        var p = (root["profiles"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(x => x["id"]?.GetValue<string>() == profileId);
        var name = LayoutBuilder.Localize(p?["name"], locale);
        return name is { Length: > 0 } ? "tab:" + name : null;
    }

    /// <summary>After a restore or import: the old undo steps would put the replaced keys back, so they go.</summary>
    public void ClearUndo() { _write.Wait(); try { _undo.Clear(); } finally { _write.Release(); } }

    private static readonly JsonDocumentOptions DocOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private JsonObject ReadLayout(string? text = null) =>
        JsonNode.Parse(text ?? File.ReadAllText(LayoutFile), documentOptions: DocOptions) as JsonObject
        ?? throw new EditException("edit.invalid", "layout file is not a JSON object");

    public JsonObject Read() => ReadLayout();

    public async Task<bool> EditAsync(string reason, Func<JsonObject, bool> change, bool undoable)
    {
        await _write.WaitAsync();
        try
        {
            var before = File.ReadAllText(LayoutFile);
            var root = ReadLayout(before);
            if (!change(root)) return false;
            var after = WriteLayout(root);
            if (undoable)
            {
                _undo.Push((before, after, reason));
                if (_undo.Count > MaxUndo) TrimUndo();
            }
            _log.LogInformation("Layout: {Reason}", reason);
            return true;
        }
        finally { _write.Release(); }
    }

    /// <summary>Atomic write; the version before this change stays in default.json.bak.</summary>
    private string WriteLayout(JsonObject root) => WriteLayoutText(root.ToJsonString(WriteOptions));

    private string WriteLayoutText(string text)
    {
        var tmp = LayoutFile + ".tmp";
        File.WriteAllText(tmp, text);
        // Another program reading the file for a moment (antivirus, cloud sync, an editor) makes the swap fail: retry
        // briefly instead of losing the change.
        for (var attempt = 1; ; attempt++)
        {
            try { File.Replace(tmp, LayoutFile, LayoutFile + ".bak"); return text; }
            catch (IOException) when (attempt < 20) { Thread.Sleep(25 * attempt); }
            catch (UnauthorizedAccessException) when (attempt < 20) { Thread.Sleep(25 * attempt); }
        }
    }

    // ---------- undo (PC editor) ----------

    private const int MaxUndo = 50;
    private Stack<(string Before, string After, string Op)> _undo = new();

    /// <summary>How many PC-editor changes can be undone now.</summary>
    public int UndoCount => _undo.Count;

    private void TrimUndo() => _undo = new Stack<(string, string, string)>(_undo.Take(MaxUndo).Reverse());

    /// <summary>
    /// Puts the layout file back as it was before the last PC-editor change. Refused (and the history dropped)
    /// when the file changed some other way since (a phone edit, a hand edit): undoing would lose that change.
    /// </summary>
    public async Task<EditorResultMessage> UndoAsync(string id, string? locale)
    {
        await _write.WaitAsync();
        try
        {
            if (!_undo.TryPeek(out var top))
                return new EditorResultMessage(id, false, Error: new EditorError("edit.nothing-to-undo", Texts("edit.nothing-to-undo", "", locale)));
            if (File.ReadAllText(LayoutFile) != top.After)
            {
                _undo.Clear();
                return new EditorResultMessage(id, false, Error: new EditorError("edit.changed-elsewhere", Texts("edit.changed-elsewhere", "", locale)));
            }
            WriteLayoutText(top.Before);
            _undo.Pop();
            _log.LogInformation("Editor: undo {Op}", top.Op);
            return new EditorResultMessage(id, true, new JsonObject { ["undone"] = top.Op, ["undoLeft"] = _undo.Count });
        }
        finally { _write.Release(); }
    }

    // ---------- images ----------

    /// <summary>Stores a PNG/JPEG from the deck as images/&lt;sha256&gt;.png|jpg; the key icon is "img:&lt;sha256&gt;".</summary>
    private async Task<JsonObject> SaveImageAsync(string base64)
    {
        byte[] bytes;
        try { bytes = Convert.FromBase64String(base64); }
        catch (FormatException) { throw new EditException("edit.invalid", "picture data is not base64"); }
        if (bytes.Length > MaxImageBytes) throw new EditException("edit.image-too-big", $"{bytes.Length / 1024} KB (max {MaxImageBytes / 1024} KB)");
        var ext = bytes is [0x89, 0x50, 0x4E, 0x47, ..] ? "png" : bytes is [0xFF, 0xD8, 0xFF, ..] ? "jpg"
            : throw new EditException("edit.invalid", "only PNG or JPEG pictures");
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        Directory.CreateDirectory(ImagesDir);
        var path = Path.Combine(ImagesDir, $"{hash}.{ext}");
        if (!File.Exists(path)) await File.WriteAllBytesAsync(path, bytes);
        return new JsonObject { ["icon"] = "img:" + hash };
    }

    /// <summary>The stored picture for a hash (null when unknown). Hash must be 64 hex chars.</summary>
    public string? ImagePath(string hash)
    {
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) return null;
        foreach (var ext in new[] { "png", "jpg" })
        {
            var p = Path.Combine(ImagesDir, $"{hash.ToLowerInvariant()}.{ext}");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    // ---------- texts ----------

    private static readonly Dictionary<string, (string en, string bg, string ru)> Messages = new()
    {
        ["edit.not-found"] = ("Not found", "Не е намерено", "Не найдено"),
        ["edit.read-only"] = ("This can't be changed here", "Това не може да се промени тук", "Здесь это нельзя изменить"),
        ["edit.cannot-move"] = ("This key can't move", "Този бутон не може да се мести", "Эту кнопку нельзя переместить"),
        ["edit.invalid"] = ("Something is missing", "Нещо липсва", "Чего-то не хватает"),
        ["edit.image-too-big"] = ("The picture is too big", "Картинката е твърде голяма", "Картинка слишком большая"),
        ["edit.unknown-op"] = ("Unknown editor request", "Непозната заявка", "Неизвестный запрос"),
        ["edit.nothing-to-undo"] = ("Nothing to undo", "Няма какво да се отмени", "Нечего отменять"),
        ["edit.chat-tab"] = ("A chat tab has no keys", "Разделът за чат няма бутони", "У вкладки чата нет кнопок"),
        ["edit.chat-exists"] = ("There is a chat tab already", "Вече има раздел за чат", "Вкладка чата уже есть"),
        ["edit.last-one"] = ("This is the last one", "Това е последното", "Это последнее"),
        ["edit.changed-elsewhere"] = ("The keys were changed somewhere else (a phone or the file), so undo is off", "Бутоните са променени другаде (телефон или файла), затова отмяната е спряна", "Кнопки изменены в другом месте (телефон или файл), поэтому отмена отключена"),
    };

    private static string Texts(string code, string detail, string? locale) =>
        Messages.TryGetValue(code, out var t) ? Lang.Pick(locale, t) + (detail.Length > 0 ? ": " + detail : "") : ErrorTexts.Format(code, detail, locale);
}
