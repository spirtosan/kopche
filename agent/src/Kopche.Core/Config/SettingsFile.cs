using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;

namespace Kopche.Core.Config;

/// <summary>
/// settings.json as a file: "is it readable?" (before a restart) and changing one value while keeping everything else
/// exactly as the person wrote it (order, unknown fields, comments, spacing) — the PC editor's Settings page writes
/// through this.
/// </summary>
public static class SettingsFile
{
    public const string Name = "settings.json";

    private static readonly JsonReaderOptions ReaderOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>Where the file can't be read: 1-based line and column, and the parser's own words (for the log).</summary>
    public sealed record Problem(int Line, int Column, string Detail);

    public static string PathIn(string configDir) => Path.Combine(configDir, Name);

    /// <summary>null = the file is fine (or there is none: Kopche then uses its defaults).</summary>
    public static Problem? Check(string configDir)
    {
        var path = PathIn(configDir);
        return File.Exists(path) ? Check(Backup.SettingsFiles.ReadShared(path)) : null;
    }

    public static Problem? Check(byte[] json)
    {
        try
        {
            var r = new Utf8JsonReader(Backup.SettingsFiles.StripBom(json), ReaderOptions);
            if (!r.Read()) return new Problem(1, 1, "empty file");
            if (r.TokenType != JsonTokenType.StartObject) return new Problem(1, 1, "the file must start with {");
            while (r.Read()) { }
            return null;
        }
        catch (JsonException e) { return new Problem((int)(e.LineNumber ?? 0) + 1, (int)(e.BytePositionInLine ?? 0) + 1, e.Message); }
    }

    /// <summary>A short, clear message: which line is wrong, and that Kopche keeps running.</summary>
    public static string ProblemText(Problem p, string? locale) => Lang.Pick(locale, (
        $"settings.json has a mistake on line {p.Line}, so Kopche did not restart. It keeps running with the settings it has now. Look at line {p.Line} and the line before it (often a missing comma or quote), save the file, then try again.",
        $"settings.json има грешка на ред {p.Line}, затова Kopche не се рестартира. Той продължава да работи с настройките, които има сега. Вижте ред {p.Line} и реда преди него (често липсва запетая или кавичка), запазете файла и опитайте пак.",
        $"В settings.json ошибка в строке {p.Line}, поэтому Kopche не перезапустился. Он продолжает работать с текущими настройками. Посмотрите строку {p.Line} и строку перед ней (часто не хватает запятой или кавычки), сохраните файл и попробуйте снова."));

    /// <summary>The same for a change that could not be written (the Settings page).</summary>
    public static string WriteProblemText(Problem p, string? locale) => Lang.Pick(locale, (
        $"settings.json has a mistake on line {p.Line}, so nothing was changed. Fix the file (often a missing comma or quote), then try again.",
        $"settings.json има грешка на ред {p.Line}, затова нищо не е променено. Поправете файла (често липсва запетая или кавичка) и опитайте пак.",
        $"В settings.json ошибка в строке {p.Line}, поэтому ничего не изменено. Исправьте файл (часто не хватает запятой или кавычки) и попробуйте снова."));

    /// <summary>
    /// Sets one value (e.g. <c>["plugins", "enabled", "keys.send"]</c> = true) and returns the new file. Everything else
    /// stays byte for byte: only the old value is replaced, or the missing member is added at the end of its object.
    /// Throws <see cref="JsonException"/> when the file can't be read.
    /// </summary>
    public static byte[] Set(byte[] file, IReadOnlyList<string> path, JsonNode? value)
    {
        if (path.Count == 0) throw new ArgumentException("empty path", nameof(path));
        var bom = file is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0;
        var json = file.AsSpan(bom).ToArray();
        if (json.AsSpan().Trim(" \t\r\n"u8).Length == 0) json = "{}"u8.ToArray();
        var r = new Utf8JsonReader(json, ReaderOptions);
        if (!r.Read() || r.TokenType != JsonTokenType.StartObject) throw new JsonException("settings.json must be an object");
        var obj = ReadObject(ref r);
        var newline = json.AsSpan().IndexOf("\r\n"u8) >= 0 ? "\r\n" : "\n";

        for (var i = 0; i < path.Count; i++)
        {
            var member = obj.Members.LastOrDefault(m => m.Name == path[i]);
            if (member == null) return Join(file[..bom], Insert(json, obj, path[i], Nest(path, i + 1, value), newline));
            if (i == path.Count - 1 || member.Child == null)
                return Join(file[..bom], Replace(json, member.ValueStart, member.ValueEnd, Text(Nest(path, i + 1, value))));
            obj = member.Child;
        }
        throw new InvalidOperationException("unreachable");
    }

    /// <summary>Reads the file, sets one value, writes it back (via a temporary file, so a crash never leaves half a file).</summary>
    public static void SetInFile(string configDir, IReadOnlyList<string> path, JsonNode? value)
    {
        var file = PathIn(configDir);
        var before = File.Exists(file) ? Backup.SettingsFiles.ReadShared(file) : "{}"u8.ToArray();
        var after = Set(before, path, value);
        Backup.RestorePointStore.WriteAtomic(file, after);
        ConfigRescue.Remember(configDir, Name);
    }

    // ---------- the small reader behind Set ----------

    private sealed class Obj
    {
        public int Open, Close;
        public readonly List<Member> Members = [];
    }

    private sealed class Member
    {
        public required string Name;
        public int NameStart, ValueStart, ValueEnd;
        public Obj? Child;
    }

    private static Obj ReadObject(ref Utf8JsonReader r)
    {
        var o = new Obj { Open = (int)r.TokenStartIndex };
        while (r.Read())
        {
            if (r.TokenType == JsonTokenType.EndObject) { o.Close = (int)r.TokenStartIndex; return o; }
            var m = new Member { Name = r.GetString()!, NameStart = (int)r.TokenStartIndex };
            r.Read();
            m.ValueStart = (int)r.TokenStartIndex;
            switch (r.TokenType)
            {
                case JsonTokenType.StartObject:
                    m.Child = ReadObject(ref r);
                    m.ValueEnd = m.Child.Close + 1;
                    break;
                case JsonTokenType.StartArray:
                    r.Skip();
                    m.ValueEnd = (int)r.TokenStartIndex + 1;
                    break;
                default:
                    m.ValueEnd = (int)r.BytesConsumed;
                    break;
            }
            o.Members.Add(m);
        }
        throw new JsonException("settings.json ends too early");
    }

    /// <summary>The value for path[from..]: the value itself, or objects around it for the parts that are missing.</summary>
    private static JsonNode? Nest(IReadOnlyList<string> path, int from, JsonNode? value)
    {
        var node = value?.DeepClone();
        for (var i = path.Count - 1; i >= from; i--) node = new JsonObject { [path[i]] = node };
        return node;
    }

    private static readonly JsonSerializerOptions Compact = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Text(JsonNode? node) => node?.ToJsonString(Compact) ?? "null";

    private static byte[] Insert(byte[] json, Obj o, string name, JsonNode? value, string newline)
    {
        var member = JsonSerializer.Serialize(name, Compact) + ": " + Text(value);
        if (o.Members.Count == 0) return Replace(json, o.Open + 1, o.Close, " " + member + " ");
        var last = o.Members[^1];
        // Same indentation as the member before it when that one starts its own line; else on the same line.
        var lineStart = last.NameStart;
        while (lineStart > 0 && json[lineStart - 1] is not (byte)'\n') lineStart--;
        var indent = json.AsSpan(lineStart, last.NameStart - lineStart);
        var sep = indent.Trim(" \t"u8).Length == 0 && lineStart > o.Open ? "," + newline + Encoding.UTF8.GetString(indent) : ", ";
        return Replace(json, last.ValueEnd, last.ValueEnd, sep + member);
    }

    private static byte[] Replace(byte[] json, int start, int end, string text) =>
        [.. json.AsSpan(0, start), .. Encoding.UTF8.GetBytes(text), .. json.AsSpan(end)];

    private static byte[] Join(byte[] a, byte[] b) => [.. a, .. b];
}
