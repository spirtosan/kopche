using System.Text.Json;
using Kopche.Core.Actions;

namespace Kopche.Core.Config;

/// <summary>
/// "Broken files never stop Kopche" (M18). Every time settings.json, the layout or a recipe file is read without
/// problems, a quiet copy goes to <c>last-good\</c>. A file that can't be used at start-up is moved aside
/// (<c>settings.broken-2026-12-06-1430.json</c>, never deleted) and its last good copy — or the built-in one — is put in
/// its place, so Kopche starts anyway and the tray says what happened.
/// </summary>
public static class ConfigRescue
{
    /// <summary>The quiet copies (not carried by restore points or exports: this PC only).</summary>
    public const string FolderName = "last-good";

    /// <summary>A file that was moved aside: <paramref name="File"/> and <paramref name="MovedTo"/> are relative to the
    /// settings folder; <paramref name="Line"/> is null when the file reads fine but can't be used (e.g. a missing part).
    /// <paramref name="From"/>: "last-good" (the last good copy), "defaults" (the built-in one) or "none".</summary>
    public sealed record Rescued(string File, string MovedTo, int? Line, string Detail, string From);

    /// <summary>Moved-aside files carry this in their name; loaders and backups skip them.</summary>
    public static bool IsBroken(string fileName) => Path.GetFileName(fileName).Contains(".broken-", StringComparison.OrdinalIgnoreCase);

    private static string LastGoodPath(string configDir, string rel) => Path.Combine(configDir, FolderName, rel);

    /// <summary>Keeps a quiet copy of a file that was just read without problems (only when it changed).</summary>
    public static void Remember(string configDir, string rel)
    {
        try
        {
            var src = Path.Combine(configDir, rel);
            if (!File.Exists(src)) return;
            var bytes = Backup.SettingsFiles.ReadShared(src);
            var dst = LastGoodPath(configDir, rel);
            if (File.Exists(dst) && File.ReadAllBytes(dst).AsSpan().SequenceEqual(bytes)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            Backup.RestorePointStore.WriteAtomic(dst, bytes);
        }
        catch (IOException) { } // a quiet copy is a bonus; never stop anything for it
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>The layout and every recipe file were read without problems.</summary>
    public static void RememberLayout(string configDir, string layoutName = "default")
    {
        Remember(configDir, Path.Combine("layouts", layoutName + ".json"));
        var recipes = Path.Combine(configDir, "recipes");
        if (Directory.Exists(recipes))
            foreach (var f in Directory.EnumerateFiles(recipes, "*.json").Where(f => !IsBroken(f)))
                Remember(configDir, Path.Combine("recipes", Path.GetFileName(f)));
    }

    /// <summary>
    /// Before start: settings.json. <paramref name="tryRead"/> reads it the way Kopche does (wrong types count as
    /// broken too). Returns what was moved aside, or null when the file is fine.
    /// </summary>
    public static Rescued? RescueSettings(string configDir, string defaultsDir, Action<string> tryRead, DateTime now)
    {
        var path = SettingsFile.PathIn(configDir);
        if (!File.Exists(path)) return null;
        if (Problem(path, tryRead) is not { } p) { Remember(configDir, SettingsFile.Name); return null; }
        return Replace(configDir, defaultsDir, SettingsFile.Name, p, tryRead, now);
    }

    /// <summary>
    /// Before start: the layout and the recipes. <paramref name="tryLoad"/> loads them the way Kopche does. Files that
    /// aren't JSON are found one by one; a layout that reads but can't be used is blamed on the layout file. Returns
    /// what was moved aside (empty when everything is fine).
    /// </summary>
    public static IReadOnlyList<Rescued> RescueLayout(string configDir, string defaultsDir, Action tryLoad, DateTime now, string layoutName = "default")
    {
        var done = new List<Rescued>();
        var layoutRel = Path.Combine("layouts", layoutName + ".json");
        for (var round = 0; round < 3; round++)
        {
            Exception? failed = null;
            try { tryLoad(); }
            catch (Exception e) when (e is JsonException or InvalidDataException or InvalidOperationException or FormatException or KeyNotFoundException or IOException or ArgumentException) { failed = e; }
            if (failed == null)
            {
                RememberLayout(configDir, layoutName);
                return done;
            }
            var broken = new List<(string rel, (int? line, string detail) p)>();
            foreach (var rel in new[] { layoutRel }.Concat(RecipeFiles(configDir)))
                if (JsonProblem(Path.Combine(configDir, rel)) is { } jp) broken.Add((rel, jp));
            if (broken.Count == 0)
            {
                if (done.Any(d => d.File == layoutRel) || !File.Exists(Path.Combine(configDir, layoutRel))) break; // nothing more to try
                broken.Add((layoutRel, (null, failed.Message)));
            }
            foreach (var (rel, p) in broken) done.Add(Replace(configDir, defaultsDir, rel, p, null, now));
        }
        // Still not usable: let the start fail as before (the message says why); what was moved stays moved.
        return done;
    }

    private static IEnumerable<string> RecipeFiles(string configDir)
    {
        var dir = Path.Combine(configDir, "recipes");
        return Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "*.json").Where(f => !IsBroken(f)).Order(StringComparer.OrdinalIgnoreCase).Select(f => Path.Combine("recipes", Path.GetFileName(f)))
            : [];
    }

    /// <summary>Not JSON (or not an object): the line and the parser's words. null = reads fine.</summary>
    private static (int? line, string detail)? JsonProblem(string path)
    {
        if (!File.Exists(path)) return null;
        return SettingsFile.Check(Backup.SettingsFiles.ReadShared(path)) is { } p ? (p.Line, p.Detail) : null;
    }

    private static (int? line, string detail)? Problem(string path, Action<string>? tryRead)
    {
        if (JsonProblem(path) is { } jp) return jp;
        if (tryRead == null) return null;
        try { tryRead(path); return null; }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or InvalidCastException or ArgumentException) { return (null, e.Message); }
    }

    /// <summary>Moves the file aside and puts the last good copy (if it is usable) or the built-in one in its place.</summary>
    private static Rescued Replace(string configDir, string defaultsDir, string rel, (int? line, string detail) p, Action<string>? tryRead, DateTime now)
    {
        var path = Path.Combine(configDir, rel);
        var movedTo = BrokenName(path, now);
        File.Move(path, movedTo);
        var from = "none";
        var lastGood = LastGoodPath(configDir, rel);
        var builtIn = Path.Combine(defaultsDir, rel);
        if (File.Exists(lastGood) && Problem(lastGood, tryRead) == null) { File.Copy(lastGood, path); from = "last-good"; }
        else if (File.Exists(builtIn)) { File.Copy(builtIn, path); from = "defaults"; }
        return new Rescued(rel.Replace('\\', '/'), Path.GetRelativePath(configDir, movedTo).Replace('\\', '/'), p.line, p.detail, from);
    }

    /// <summary><c>settings.json</c> → <c>settings.broken-2026-12-06-1430.json</c> (-2, -3 … if taken).</summary>
    public static string BrokenName(string path, DateTime now)
    {
        var dir = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var name = $"{stem}.broken-{now:yyyy-MM-dd-HHmm}";
        var candidate = Path.Combine(dir, name + ".json");
        for (var i = 2; File.Exists(candidate); i++) candidate = Path.Combine(dir, $"{name}-{i}.json");
        return candidate;
    }

    /// <summary>What the tray says, in the PC's language: which file, which line, what Kopche used instead.</summary>
    public static string Text(Rescued r, string? locale)
    {
        var moved = Path.GetFileName(r.MovedTo);
        var what = r.Line is { } line
            ? Lang.Pick(locale, ($"{r.File} has a mistake on line {line}", $"{r.File} има грешка на ред {line}", $"В {r.File} ошибка в строке {line}"))
            : Lang.Pick(locale, ($"{r.File} could not be used ({r.Detail})", $"{r.File} не може да се използва ({r.Detail})", $"{r.File} нельзя использовать ({r.Detail})"));
        var instead = r.From switch
        {
            "last-good" => Lang.Pick(locale, ("so Kopche started with your last good copy", "затова Kopche тръгна с последното ви работещо копие", "поэтому Kopche запустился с вашей последней рабочей копией")),
            "defaults" => Lang.Pick(locale, ("so Kopche started with the built-in version", "затова Kopche тръгна с вградената версия", "поэтому Kopche запустился со встроенной версией")),
            _ => Lang.Pick(locale, ("so Kopche started without it", "затова Kopche тръгна без него", "поэтому Kopche запустился без него")),
        };
        var kept = Lang.Pick(locale, (
            $"The broken file is kept as {moved}. Nothing was deleted.",
            $"Счупеният файл е запазен като {moved}. Нищо не е изтрито.",
            $"Сломанный файл сохранён как {moved}. Ничего не удалено."));
        return $"{what}, {instead}. {kept}";
    }
}
