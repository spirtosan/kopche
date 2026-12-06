using System.Text;
using System.Text.RegularExpressions;
using Kopche.Core.Protocol;

namespace Kopche.Core.Chat;

/// <summary>One line of Twitch chat (IRC with tags): <c>@tags :prefix COMMAND params :trailing</c>.</summary>
public sealed record IrcLine(IReadOnlyDictionary<string, string> Tags, string? Prefix, string Command, IReadOnlyList<string> Params)
{
    public string? Trailing => Params.Count > 0 ? Params[^1] : null;
    public string Tag(string name) => Tags.TryGetValue(name, out var v) ? v : "";
    /// <summary>The login in the prefix (<c>nick!nick@nick.tmi.twitch.tv</c>).</summary>
    public string? Login => Prefix is { } p && p.IndexOf('!') is var i and > 0 ? p[..i] : null;
}

/// <summary>What one Twitch line means for the chat tab.</summary>
public abstract record ChatEvent;
/// <summary>A new line (<paramref name="Login"/> = who wrote it, kept for "remove this person's messages").</summary>
public sealed record ChatAdd(ChatLine Line, string Login) : ChatEvent;
/// <summary>A moderator deleted one message.</summary>
public sealed record ChatRemove(string Id) : ChatEvent;
/// <summary>A timeout or ban: that person's messages go.</summary>
public sealed record ChatRemoveUser(string Login) : ChatEvent;
/// <summary>"/clear": the whole chat goes.</summary>
public sealed record ChatClearAll : ChatEvent;

/// <summary>
/// Reads Twitch's chat lines (https://dev.twitch.tv/docs/chat/irc/). Read only and anonymous: no account, no token.
/// </summary>
public static class TwitchIrc
{
    public const string Url = "wss://irc-ws.chat.twitch.tv:443";
    /// <summary>A message longer than this is cut (Twitch's own limit is 500).</summary>
    public const int MaxText = 500;

    /// <summary>The lines that open an anonymous, read-only connection and join one channel.</summary>
    public static IEnumerable<string> Hello(string channel, int number) =>
    [
        "CAP REQ :twitch.tv/tags twitch.tv/commands",
        "PASS SCHMOOPIIE",
        $"NICK justinfan{number}",
        $"JOIN #{channel}",
    ];

    /// <summary>
    /// What the person typed → a Twitch login: "MyChannel", "@mychannel", "#mychannel" and
    /// "https://www.twitch.tv/mychannel" all give "mychannel". "" = none. null = not a channel name.
    /// </summary>
    public static string? NormalizeChannel(string? text)
    {
        var s = (text ?? "").Trim();
        if (s.Length == 0) return "";
        var m = Regex.Match(s, @"^(?:https?://)?(?:www\.|m\.)?twitch\.tv/([^/?#\s]+)", RegexOptions.IgnoreCase);
        if (m.Success) s = m.Groups[1].Value;
        s = s.TrimStart('@', '#').ToLowerInvariant();
        return Regex.IsMatch(s, "^[a-z0-9_]{2,25}$") ? s : null;
    }

    public static IrcLine? Parse(string raw)
    {
        var s = raw.TrimEnd('\r', '\n');
        if (s.Length == 0) return null;
        var tags = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = 0;
        if (s[0] == '@')
        {
            var end = s.IndexOf(' ');
            if (end < 0) return null;
            foreach (var pair in s[1..end].Split(';'))
            {
                var eq = pair.IndexOf('=');
                if (eq < 0) tags[pair] = "";
                else tags[pair[..eq]] = UnescapeTag(pair[(eq + 1)..]);
            }
            i = end + 1;
        }
        while (i < s.Length && s[i] == ' ') i++;
        string? prefix = null;
        if (i < s.Length && s[i] == ':')
        {
            var end = s.IndexOf(' ', i);
            if (end < 0) return null;
            prefix = s[(i + 1)..end];
            i = end + 1;
        }
        var rest = s[i..];
        string? trailing = null;
        var colon = rest.IndexOf(" :", StringComparison.Ordinal);
        if (colon >= 0) { trailing = rest[(colon + 2)..]; rest = rest[..colon]; }
        var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count == 0) return null;
        var command = words[0];
        var ps = words.Skip(1).ToList();
        if (trailing != null) ps.Add(trailing);
        return new IrcLine(tags, prefix, command, ps);
    }

    /// <summary>Tag values escape ';' ' ' '\' CR LF (https://ircv3.net/specs/extensions/message-tags#escaping-values).</summary>
    internal static string UnescapeTag(string v)
    {
        if (!v.Contains('\\')) return v;
        var sb = new StringBuilder(v.Length);
        for (var i = 0; i < v.Length; i++)
        {
            if (v[i] != '\\' || i == v.Length - 1) { if (v[i] != '\\') sb.Append(v[i]); continue; }
            sb.Append(v[++i] switch { ':' => ';', 's' => ' ', '\\' => '\\', 'r' => '\r', 'n' => '\n', var c => c });
        }
        return sb.ToString();
    }

    /// <summary>A chat line, a deletion, or null for everything else (PING, joins, room state…).</summary>
    public static ChatEvent? ToEvent(IrcLine line, Func<long>? now = null)
    {
        long Ts() => long.TryParse(line.Tag("tmi-sent-ts"), out var ts) ? ts : (now?.Invoke() ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        string Name(string login) => line.Tag("display-name") is { Length: > 0 } d ? d : login;
        string? Color() => Regex.IsMatch(line.Tag("color"), "^#[0-9A-Fa-f]{6}$") ? line.Tag("color").ToUpperInvariant() : null;
        string Id() => line.Tag("id") is { Length: > 0 } id ? id : "x-" + Guid.NewGuid().ToString("N")[..12];

        switch (line.Command)
        {
            case "PRIVMSG":
            {
                var login = line.Login ?? "";
                var text = line.Trailing ?? "";
                string? kind = null;
                if (text.StartsWith("\u0001ACTION ", StringComparison.Ordinal) && text.EndsWith('\u0001'))
                {
                    // "/me waves": Twitch counts the emote positions inside the words only.
                    text = text[8..^1];
                    kind = "me";
                }
                return new ChatAdd(new ChatLine(Id(), Ts(), "twitch", Name(login), Color(), Split(text, line.Tag("emotes")), kind), login);
            }
            case "USERNOTICE":
            {
                // Subs, gift subs, raids…: Twitch's own sentence, then what the person wrote (if anything).
                var login = line.Tag("login") is { Length: > 0 } l ? l : line.Login ?? "";
                var parts = new List<ChatPart>();
                if (line.Tag("system-msg") is { Length: > 0 } sys) parts.Add(new ChatPart(Cut(sys)));
                if (line.Command == "USERNOTICE" && line.Params.Count > 1 && line.Trailing is { Length: > 0 } said)
                {
                    if (parts.Count > 0) parts.Add(new ChatPart(" — "));
                    parts.AddRange(Split(said, line.Tag("emotes")));
                }
                if (parts.Count == 0) return null;
                return new ChatAdd(new ChatLine(Id(), Ts(), "twitch", Name(login), Color(), parts, "event"), login);
            }
            case "CLEARMSG":
                return line.Tag("target-msg-id") is { Length: > 0 } target ? new ChatRemove(target) : null;
            case "CLEARCHAT":
                return line.Params.Count > 1 && line.Trailing is { Length: > 0 } user ? new ChatRemoveUser(user.ToLowerInvariant()) : new ChatClearAll();
            default:
                return null;
        }
    }

    /// <summary>
    /// Text + Twitch's emote positions ("25:0-4,12-16/1902:6-10", counted in Unicode characters) → text and emote
    /// parts in order. Positions that don't fit the text are ignored (then the words simply stay text).
    /// </summary>
    public static IReadOnlyList<ChatPart> Split(string text, string emotes)
    {
        var chars = new List<string>();
        foreach (var r in text.EnumerateRunes()) chars.Add(r.ToString());
        var ranges = new List<(int start, int end, string id)>();
        foreach (var e in (emotes ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = e.IndexOf(':');
            if (colon <= 0) continue;
            var id = e[..colon];
            if (!Regex.IsMatch(id, "^[A-Za-z0-9_]{1,64}$")) continue;
            foreach (var r in e[(colon + 1)..].Split(','))
                if (r.Split('-') is [var a, var b] && int.TryParse(a, out var s) && int.TryParse(b, out var en) && s >= 0 && en >= s && en < chars.Count)
                    ranges.Add((s, en, id));
        }
        ranges.Sort((x, y) => x.start.CompareTo(y.start));
        var parts = new List<ChatPart>();
        var pos = 0;
        var length = 0;
        foreach (var (s, en, id) in ranges)
        {
            if (s < pos) continue; // overlapping: keep the first
            if (s > pos) parts.Add(new ChatPart(string.Concat(chars.Skip(pos).Take(s - pos))));
            parts.Add(new ChatPart(string.Concat(chars.Skip(s).Take(en - s + 1)), id));
            pos = en + 1;
        }
        if (pos < chars.Count) parts.Add(new ChatPart(string.Concat(chars.Skip(pos))));
        // Long messages are cut (text parts only; emotes count as their name).
        var cut = new List<ChatPart>();
        foreach (var p in parts)
        {
            if (length >= MaxText) break;
            var room = MaxText - length;
            cut.Add(p.Emote == null && p.Text.Length > room ? p with { Text = p.Text[..room] + "…" } : p);
            length += p.Text.Length;
        }
        return cut.Count > 0 ? cut : [new ChatPart("")];
    }

    private static string Cut(string s) => s.Length > MaxText ? s[..MaxText] + "…" : s;
}
