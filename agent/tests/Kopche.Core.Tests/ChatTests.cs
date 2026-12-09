using System.Collections.Concurrent;
using Kopche.Core.Chat;
using Kopche.Core.Config;
using Kopche.Core.Protocol;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kopche.Core.Tests;

/// <summary>M27: Twitch chat on the deck — reading Twitch's lines and the hub that keeps and batches them.</summary>
public class ChatTests
{
    [Theory]
    [InlineData("MyChannel", "mychannel")]
    [InlineData("  @my_channel ", "my_channel")]
    [InlineData("#streamer42", "streamer42")]
    [InlineData("https://www.twitch.tv/SomeOne", "someone")]
    [InlineData("twitch.tv/someone?ref=x", "someone")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    public void Channel_names_are_cleaned_up(string typed, string expected) => Assert.Equal(expected, TwitchIrc.NormalizeChannel(typed));

    [Theory]
    [InlineData("two words")]
    [InlineData("name!")]
    [InlineData("a")]
    [InlineData("averyveryveryverylongname1234")]
    public void Wrong_channel_names_are_refused(string typed) => Assert.Null(TwitchIrc.NormalizeChannel(typed));

    [Fact]
    public void A_message_with_tags_colour_and_emotes_becomes_a_chat_line()
    {
        var raw = "@badge-info=;color=#1E90FF;display-name=Viewer_One;emotes=25:0-4,12-16/1902:6-10;id=abc-1;tmi-sent-ts=1700000000000 " +
                  ":viewer_one!viewer_one@viewer_one.tmi.twitch.tv PRIVMSG #chan :Kappa Keepo Kappa hi";
        var add = Assert.IsType<ChatAdd>(TwitchIrc.ToEvent(TwitchIrc.Parse(raw)!));
        Assert.Equal("viewer_one", add.Login);
        var l = add.Line;
        Assert.Equal(("abc-1", 1700000000000L, "twitch", "Viewer_One", "#1E90FF"), (l.Id, l.Ts, l.Platform, l.User, l.Color));
        Assert.Null(l.Kind);
        Assert.Equal([new ChatPart("Kappa", "25"), new ChatPart(" "), new ChatPart("Keepo", "1902"), new ChatPart(" "), new ChatPart("Kappa", "25"), new ChatPart(" hi")], l.Parts);
    }

    [Fact]
    public void Emote_positions_count_unicode_characters_not_utf16()
    {
        // "😀 Kappa": the emoji is 2 UTF-16 units but one character for Twitch.
        Assert.Equal([new ChatPart("😀 "), new ChatPart("Kappa", "25")], TwitchIrc.Split("😀 Kappa", "25:2-6"));
    }

    [Fact]
    public void Positions_outside_the_text_are_ignored() =>
        Assert.Equal([new ChatPart("hi")], TwitchIrc.Split("hi", "25:0-9/../x:5-5/y:1-0"));

    [Fact]
    public void Long_messages_are_cut()
    {
        var parts = TwitchIrc.Split(new string('a', 700), "");
        Assert.Equal(TwitchIrc.MaxText + 1, parts[0].Text.Length);
        Assert.EndsWith("…", parts[0].Text);
    }

    [Fact]
    public void Slash_me_and_names_without_display_name()
    {
        var e = TwitchIrc.ToEvent(TwitchIrc.Parse(":bob!bob@bob.tmi.twitch.tv PRIVMSG #c :\u0001ACTION waves\u0001")!);
        var line = Assert.IsType<ChatAdd>(e).Line;
        Assert.Equal(("bob", "me", "waves"), (line.User, line.Kind, line.Parts[0].Text));
        Assert.Null(line.Color);
    }

    [Fact]
    public void Tag_values_are_unescaped() =>
        Assert.Equal("a b;c\\d", TwitchIrc.UnescapeTag("a\\sb\\:c\\\\d"));

    [Fact]
    public void Subs_and_raids_are_events_with_twitchs_own_words()
    {
        var raw = "@display-name=Ann;login=ann;msg-id=resub;system-msg=Ann\\ssubscribed\\sfor\\s5\\smonths!;id=u1;tmi-sent-ts=1 :tmi.twitch.tv USERNOTICE #c :great stream";
        var line = Assert.IsType<ChatAdd>(TwitchIrc.ToEvent(TwitchIrc.Parse(raw)!)).Line;
        Assert.Equal("event", line.Kind);
        Assert.Equal("Ann subscribed for 5 months! — great stream", string.Concat(line.Parts.Select(p => p.Text)));
    }

    [Fact]
    public void Deletions_timeouts_and_clear()
    {
        Assert.Equal(new ChatRemove("abc"), TwitchIrc.ToEvent(TwitchIrc.Parse("@login=x;target-msg-id=abc :tmi.twitch.tv CLEARMSG #c :bad")!));
        Assert.Equal(new ChatRemoveUser("spammer"), TwitchIrc.ToEvent(TwitchIrc.Parse("@ban-duration=600 :tmi.twitch.tv CLEARCHAT #c :Spammer")!));
        Assert.IsType<ChatClearAll>(TwitchIrc.ToEvent(TwitchIrc.Parse(":tmi.twitch.tv CLEARCHAT #c")!));
        Assert.Null(TwitchIrc.ToEvent(TwitchIrc.Parse(":tmi.twitch.tv 366 justinfan1 #c :End of /NAMES list")!));
        Assert.Null(TwitchIrc.Parse(""));
    }

    [Fact]
    public void The_test_lines_parse_back()
    {
        var line = Assert.IsType<ChatAdd>(TwitchIrc.ToEvent(TwitchIrc.Parse(TestLines.Message("Some One", "hi; there", "#FF0000", id: "m1"))!)).Line;
        Assert.Equal(("m1", "Some One", "#FF0000", "hi; there"), (line.Id, line.User, line.Color, line.Parts[0].Text));
    }

    [Fact]
    public void Chat_messages_are_valid_protocol()
    {
        var m = new ChatMessage("live", "chan", [new ChatLine("a", 1, "twitch", "U", "#112233", [new ChatPart("hi "), new ChatPart("Kappa", "25")])], Replace: true);
        Schemas.AssertValidMessage(MessageCodec.Encode(m));
        Schemas.AssertValidMessage(MessageCodec.Encode(new ChatMessage("live", "chan", Remove: ["a"])));
        Schemas.AssertValidMessage(MessageCodec.Encode(new ChatMessage("no-channel")));
    }

    /// <summary>
    /// Against the real Twitch (needs internet): set KOPCHE_LIVE_TWITCH=&lt;a channel that is live now&gt;. Skipped otherwise.
    /// Joins anonymously and waits up to 30 s for a few messages.
    /// </summary>
    [Fact]
    public async Task Live_twitch_when_asked()
    {
        var channel = Environment.GetEnvironmentVariable("KOPCHE_LIVE_TWITCH");
        if (string.IsNullOrEmpty(channel)) return;
        var lines = new ConcurrentQueue<ChatLine>();
        var joined = false;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await new TwitchConnection().RunAsync(channel, raw =>
            {
                if (TwitchIrc.Parse(raw) is { } l && TwitchIrc.ToEvent(l) is ChatAdd a) lines.Enqueue(a.Line);
                if (lines.Count >= 3) cts.Cancel();
            }, () => joined = true, cts.Token);
        }
        catch (OperationCanceledException) { }
        Assert.True(joined, "joined the channel");
        Assert.True(lines.Count >= 3, $"got {lines.Count} messages");
        foreach (var l in lines) Console.WriteLine($"{l.User}: {string.Concat(l.Parts.Select(p => p.Emote != null ? $"[{p.Text}]" : p.Text))}");
    }

    // ---------- the hub ----------

    /// <summary>A Twitch connection in a test: records the channels it was asked for; the test feeds lines.</summary>
    private sealed class FakeConnection : IChatConnection
    {
        public readonly ConcurrentQueue<string> Channels = new();
        public volatile Action<string>? Line;
        public volatile Action? Joined;
        public volatile bool Fail;
        public CancellationToken Token;

        public async Task RunAsync(string channel, Action<string> onLine, Action onJoined, CancellationToken ct)
        {
            Channels.Enqueue(channel);
            if (Fail) throw new HttpRequestException("no internet");
            Token = ct;
            Line = onLine;
            Joined = onJoined;
            await Task.Delay(Timeout.Infinite, ct);
        }
    }

    private static (ChatHub hub, FakeConnection conn, AgentOptions options, ConcurrentQueue<ChatMessage> sent) Hub(string? channel = "chan")
    {
        var options = new AgentOptions { ConfigDir = Path.GetTempPath(), TwitchChannel = channel };
        var conn = new FakeConnection();
        var hub = new ChatHub(options, NullLogger<ChatHub>.Instance, conn);
        var sent = new ConcurrentQueue<ChatMessage>();
        hub.Updated += sent.Enqueue;
        return (hub, conn, options, sent);
    }

    private static async Task Until(Func<bool> ok, string what)
    {
        for (var i = 0; i < 250 && !ok(); i++) await Task.Delay(30);
        Assert.True(ok(), what);
    }

    [Fact]
    public async Task No_chat_tab_means_no_connection_to_twitch()
    {
        var (hub, conn, _, _) = Hub();
        await Task.Delay(200);
        Assert.Empty(conn.Channels);
        Assert.Equal("off", hub.Status);
    }

    [Fact]
    public async Task No_channel_set_says_so()
    {
        var (hub, conn, _, _) = Hub(channel: null);
        hub.SetTabPresent(true);
        await Task.Delay(200);
        Assert.Empty(conn.Channels);
        Assert.Equal("no-channel", hub.Status);
        Assert.Equal("no-channel", hub.Snapshot().Status);
    }

    [Fact]
    public async Task With_a_tab_and_a_channel_it_connects_goes_live_and_batches_lines()
    {
        var (hub, conn, _, sent) = Hub();
        hub.SetTabPresent(true);
        await Until(() => conn.Line != null, "connected");
        Assert.Equal("chan", conn.Channels.Single());
        Assert.Equal("connecting", hub.Status);
        conn.Joined!();
        await Until(() => hub.Status == "live" && sent.Any(m => m.Status == "live"), "live");
        sent.Clear();
        for (var i = 0; i < 5; i++) conn.Line!(TestLines.Message("u" + i, "hello " + i, id: "m" + i));
        await Until(() => sent.Any(m => m.Lines is { Count: > 0 }), "a batch");
        var batch = sent.Single(m => m.Lines is { Count: > 0 });
        Assert.Equal(["m0", "m1", "m2", "m3", "m4"], batch.Lines!.Select(l => l.Id)); // one batch, in order
        Assert.Null(batch.Replace);
        Assert.Equal(5, hub.Snapshot().Lines!.Count);
    }

    [Fact]
    public async Task Only_the_last_100_lines_are_kept()
    {
        var (hub, _, _, _) = Hub();
        hub.UseFake();
        hub.SetTabPresent(true);
        for (var i = 0; i < 130; i++) hub.Receive(TestLines.Message("u", "line " + i, id: "m" + i));
        var snap = hub.Snapshot();
        Assert.Equal(ChatHub.Keep, snap.Lines!.Count);
        Assert.Equal("m30", snap.Lines[0].Id);
        Assert.True(snap.Replace);
        Assert.Equal("live", snap.Status);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Deleted_messages_and_timeouts_go_away_on_the_decks()
    {
        var (hub, _, _, sent) = Hub();
        hub.UseFake();
        hub.SetTabPresent(true);
        hub.Receive(TestLines.Message("Spammer", "buy followers", id: "s1"));
        hub.Receive(TestLines.Message("Ann", "hi", id: "a1"));
        hub.Receive(TestLines.Message("Spammer", "buy followers!!", id: "s2"));
        hub.Flush();
        sent.Clear();
        hub.Receive("@ban-duration=600 :tmi.twitch.tv CLEARCHAT #test :spammer");
        hub.Flush();
        // A background flush can send its own update too: look at the update that removes lines.
        Assert.Equal(["s1", "s2"], sent.Last(m => m.Remove != null).Remove!);
        Assert.Equal(["a1"], hub.Snapshot().Lines!.Select(l => l.Id));
        hub.Receive("@target-msg-id=a1 :tmi.twitch.tv CLEARMSG #test :hi");
        hub.Flush();
        Assert.Equal(["a1"], sent.Last(m => m.Remove != null).Remove!);
        hub.Receive(TestLines.Message("Ann", "again", id: "a2"));
        hub.Receive(":tmi.twitch.tv CLEARCHAT #test");
        hub.Flush();
        var replaced = sent.Last(m => m.Replace == true);
        Assert.Empty(replaced.Lines!);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_new_channel_starts_fresh_and_removing_the_tab_disconnects()
    {
        var (hub, conn, options, sent) = Hub();
        hub.SetTabPresent(true);
        await Until(() => conn.Line != null, "connected");
        conn.Joined!();
        conn.Line!(TestLines.Message("u", "old channel", id: "o1"));
        hub.Flush();
        var first = conn.Token;
        options.TwitchChannel = "other";
        hub.SetTabPresent(false);
        await Until(() => first.IsCancellationRequested, "the old connection closed");
        Assert.Equal("off", hub.Status);
        hub.SetTabPresent(true);
        await Until(() => conn.Channels.Count == 2, "connected again");
        Assert.Equal("other", conn.Channels.Last());
        Assert.Empty(hub.Snapshot().Lines!);
        Assert.Contains(sent, m => m.Replace == true);
    }

    [Fact]
    public async Task No_internet_shows_error_and_keeps_trying()
    {
        var (hub, conn, _, _) = Hub();
        conn.Fail = true;
        hub.SetTabPresent(true);
        await Until(() => hub.Status == "error", "error");
        await Until(() => conn.Channels.Count >= 2, "a second try (after 2 s)");
        conn.Fail = false;
        hub.Dispose();
    }
}
