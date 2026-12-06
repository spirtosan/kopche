using System.Text;
using System.Text.Json.Nodes;
using Kopche.Core.Config;

namespace Kopche.Core.Tests;

/// <summary>"Settings without Notepad": Restart Kopche (start options, single-instance hand-over) and settings.json writes.</summary>
public sealed class SettingsPageTests
{
    // ---------- Restart ----------

    [Fact]
    public void Restart_carries_the_start_options_and_drops_the_one_time_ones()
    {
        var args = Restart.ArgsFor(["--test", "--config", "cfg", "--no-autostart", "--pair", "--autostart", "--port", "48300"], 4242, @"C:\work");
        Assert.Equal(["--test", "--config", @"C:\work\cfg", "--no-autostart", "--port", "48300", "--restarted-from", "4242"], args);
    }

    [Fact]
    public void Restart_twice_keeps_one_restarted_from()
    {
        var once = Restart.ArgsFor(["--test"], 10);
        var twice = Restart.ArgsFor(once, 20);
        Assert.Equal(["--test", "--restarted-from", "20"], twice);
    }

    [Fact]
    public void Editor_hand_over_is_read_once_and_checked()
    {
        Environment.SetEnvironmentVariable(Restart.HandoverVariable, Restart.Handover(51234, "0123456789abcdef0123456789abcdef"));
        Assert.Equal((51234, "0123456789abcdef0123456789abcdef"), Restart.TakeHandover());
        Assert.Null(Environment.GetEnvironmentVariable(Restart.HandoverVariable)); // programs Kopche starts never see it
        Assert.Null(Restart.TakeHandover());
        Assert.Null(Restart.Parse("99999:0123456789abcdef0123456789abcdef"));
        Assert.Null(Restart.Parse("5000:short"));
        Assert.Null(Restart.Parse("5000:../../etc/passwd/xxxxxxxxxxxxxxxx"));
        Assert.Null(Kopche.Core.Editor.EditorWeb.ValidSecret("0123456789ABCDEF0123456789abcdef"));
    }

    [Fact]
    public void The_restarted_copy_waits_for_the_old_one_to_let_go()
    {
        var name = @"Local\Kopche.Test." + Guid.NewGuid().ToString("N");
        using var oldHolds = new ManualResetEventSlim();
        using var letGo = new ManualResetEventSlim();
        var old = new Thread(() =>
        {
            using var m = new Mutex(true, name, out var first);
            Assert.True(first);
            oldHolds.Set();
            letGo.Wait();
            m.ReleaseMutex();
        });
        old.Start();
        oldHolds.Wait();

        using var mine = new Mutex(true, name, out var firstToo);
        Assert.False(firstToo); // the "second copy quits quietly" case…
        Assert.False(Restart.WaitForTurn(mine, TimeSpan.FromMilliseconds(200))); // …still held
        letGo.Set();
        Assert.True(Restart.WaitForTurn(mine, TimeSpan.FromSeconds(5))); // …and its turn once the old copy lets go
        mine.ReleaseMutex();
        old.Join();
    }

    [Fact]
    public void An_old_copy_that_died_holding_the_lock_still_hands_it_over()
    {
        var name = @"Local\Kopche.Test." + Guid.NewGuid().ToString("N");
        var old = new Thread(() => { _ = new Mutex(true, name, out _); }); // ends without letting go
        old.Start();
        old.Join();
        using var mine = new Mutex(false, name);
        Assert.True(Restart.WaitForTurn(mine, TimeSpan.FromSeconds(2)));
        mine.ReleaseMutex();
    }

    // ---------- settings.json: readable? ----------

    [Fact]
    public void A_broken_settings_file_says_which_line()
    {
        var broken = "{\n  \"language\": \"bg\",\n  \"plugins\": { \"enabled\": { \"keys.send\": true } }\n  \"dryRun\": false\n}";
        var p = SettingsFile.Check(Encoding.UTF8.GetBytes(broken));
        Assert.NotNull(p);
        Assert.Equal(4, p.Line);
        Assert.Contains("line 4", SettingsFile.ProblemText(p, "en"));
        Assert.Contains("ред 4", SettingsFile.ProblemText(p, "bg"));
        Assert.Contains("строке 4", SettingsFile.ProblemText(p, "ru"));
        Assert.Null(SettingsFile.Check(Encoding.UTF8.GetBytes("// mine\n{ \"language\": \"bg\", }")));
        Assert.Equal(1, SettingsFile.Check("[]"u8.ToArray())?.Line);
        Assert.NotNull(SettingsFile.Check(""u8.ToArray()));
    }

    [Fact]
    public void A_missing_settings_file_is_fine()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kopche-test-" + Guid.NewGuid().ToString("N")[..8]);
        Assert.Null(SettingsFile.Check(dir));
    }

    // ---------- settings.json: one value changed, the rest kept ----------

    private static string Set(string file, string path, JsonNode? value) =>
        Encoding.UTF8.GetString(SettingsFile.Set(Encoding.UTF8.GetBytes(file), path.Split('/'), value));

    [Fact]
    public void Changing_a_switch_keeps_everything_else_byte_for_byte()
    {
        const string before = """
            {
              // my own notes stay
              "zeta": 1,
              "plugins": { "enabled": { "keys.send": false, "run": false } },
              "unknownThing": { "a": [1, 2, 3] },
              "language": "auto"
            }
            """;
        var after = Set(before, "plugins/enabled/keys.send", true);
        Assert.Equal(before.Replace("\"keys.send\": false", "\"keys.send\": true"), after);
        Assert.Equal(before.Replace("\"auto\"", "\"bg\""), Set(before, "language", "bg"));
    }

    [Fact]
    public void A_missing_switch_is_added_at_the_end_of_its_own_object()
    {
        const string before = "{\r\n    \"port\": 48200,\r\n    \"plugins\": {\r\n        \"enabled\": {\r\n            \"keys.send\": false\r\n        }\r\n    }\r\n}";
        var after = Set(before, "plugins/enabled/text.type", true);
        Assert.Equal("{\r\n    \"port\": 48200,\r\n    \"plugins\": {\r\n        \"enabled\": {\r\n            \"keys.send\": false,\r\n            \"text.type\": true\r\n        }\r\n    }\r\n}", after);
        Assert.True(JsonNode.Parse(after)!["plugins"]!["enabled"]!["text.type"]!.GetValue<bool>());
    }

    [Fact]
    public void Missing_parents_are_made_and_odd_files_still_work()
    {
        Assert.Equal("{\n  \"port\": 1,\n  \"plugins\": {\"enabled\":{\"run\":true}}\n}", Set("{\n  \"port\": 1\n}", "plugins/enabled/run", true));
        Assert.Equal("{ \"language\": \"ru\" }", Set("{}", "language", "ru"));
        Assert.Equal("{ \"language\": \"ru\" }", Set("", "language", "ru"));
        Assert.Equal("{\"plugins\": {\"enabled\":{\"run\":true}}}", Set("{\"plugins\": null}", "plugins/enabled/run", true));
        Assert.Equal("{\"a\":1, \"language\": \"en\"}", Set("{\"a\":1}", "language", "en"));
        // A UTF-8 BOM (Notepad) stays.
        var bom = SettingsFile.Set([0xEF, 0xBB, 0xBF, .. "{\"language\":\"en\"}"u8], ["language"], "bg");
        Assert.Equal([0xEF, 0xBB, 0xBF, .. "{\"language\":\"bg\"}"u8], bom);
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => Set("{\"a\": }", "language", "bg"));
    }
}
