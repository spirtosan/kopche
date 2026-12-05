using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Kopche.Core.Backup;
using Kopche.Core.Config;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Kopche.Core.Tests;

/// <summary>Restore points, Export and Import (backups): round trip, secrets, timing rules, clean-up, bad zips.</summary>
public sealed class BackupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kopche-backup-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
    private readonly List<BackupService> _services = [];

    private const string Picture = "1ec6abe08eadeaf678a25d49594367855d6fb9f82ea832b2baec4ff939753bd3";

    public BackupTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        foreach (var s in _services) s.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private string NewConfig(string name, string keyLabel = "Mic", string password = "hunter2-secret", int port = 48200)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(dir, "layouts"));
        Directory.CreateDirectory(Path.Combine(dir, "recipes"));
        Directory.CreateDirectory(Path.Combine(dir, "images"));
        File.WriteAllText(Path.Combine(dir, "settings.json"),
            $$"""{ "port": {{port}}, "language": "bg", "startAtLogin": true, "obs": { "host": "127.0.0.1", "port": 4455, "password": "{{password}}", "roles": { "main": "Main" } }, "plugins": { "enabled": { "run": true } } }""");
        WriteLayout(dir, keyLabel);
        File.WriteAllText(Path.Combine(dir, "recipes", "audio.json"), """{ "recipes": { "hello": { "actions": [ { "do": "wait", "ms": 1 } ] } } }""");
        File.WriteAllText(Path.Combine(dir, "audio-groups.json"), """{ "groups": { "music": ["spotify"] } }""");
        File.WriteAllText(Path.Combine(dir, "obs-slots.json"), """{ "slots": [] }""");
        File.WriteAllText(Path.Combine(dir, "devices.json"), """{ "devices": [ { "deviceId": "d-1", "tokenHash": "abc" } ] }""");
        File.WriteAllText(Path.Combine(dir, "agent.json"), """{ "agentId": "pc-1" }""");
        File.WriteAllText(Path.Combine(dir, "apps-seen.json"), "[]");
        File.WriteAllBytes(Path.Combine(dir, "images", Picture + ".png"), [0x89, 0x50, 0x4E, 0x47, 1, 2, 3]);
        return dir;
    }

    private static void WriteLayout(string dir, string keyLabel, string extraKey = "") =>
        File.WriteAllText(Path.Combine(dir, "layouts", "default.json"),
            $$"""{ "profiles": [ { "id": "main", "name": "Gaming", "pages": [ { "id": "p1", "keys": ["mic", "pic"{{(extraKey != "" ? ", \"" + extraKey + "\"" : "")}}] } ] } ], "keys": { "mic": { "label": "{{keyLabel}}" }, "pic": { "label": "Pic", "icon": "img:{{Picture}}" }{{(extraKey != "" ? ", \"" + extraKey + "\": { \"label\": \"x\" }" : "")}} } }""");

    private BackupService Service(string dir, string agentId = "pc-1")
    {
        var s = new BackupService(new AgentOptions { ConfigDir = dir, AgentId = agentId, AgentName = "Test PC" }, NullLogger<BackupService>.Instance, _clock);
        s.Start(watch: false);
        _services.Add(s);
        return s;
    }

    private static string Label(string dir) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "layouts", "default.json")))!["keys"]!["mic"]!["label"]!.GetValue<string>();

    private static IEnumerable<string> AllText(byte[] zip)
    {
        using var z = new ZipArchive(new MemoryStream(zip));
        foreach (var e in z.Entries)
        {
            using var r = new StreamReader(e.Open());
            yield return e.FullName + "\n" + r.ReadToEnd();
        }
    }

    // ---------- export / import ----------

    [Fact]
    public void Export_then_import_on_another_PC_carries_the_keys_but_not_secrets_or_pairings()
    {
        var a = NewConfig("a", keyLabel: "From A");
        var b = NewConfig("b", keyLabel: "From B", password: "b-password", port: 50000);
        var zip = Service(a).Export(includePoints: false);

        var text = string.Join("\n", AllText(zip));
        Assert.DoesNotContain("hunter2", text);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tokenHash", text);
        Assert.DoesNotContain("devices.json", text);
        Assert.DoesNotContain("agent.json", text);
        Assert.DoesNotContain("apps-seen", text);
        Assert.Contains("images/" + Picture + ".png", text);

        var target = Service(b, agentId: "pc-2");
        File.Delete(Path.Combine(b, "images", Picture + ".png"));
        var contents = BackupService.Open(zip);
        Assert.Contains("Tabs: 1", BackupService.Describe(contents, "en"));
        target.ImportAsync(contents).GetAwaiter().GetResult();

        Assert.Equal("From A", Label(b));
        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(b, "settings.json")))!;
        Assert.Equal(50000, settings["port"]!.GetValue<int>());                 // this PC's port kept
        Assert.Equal("b-password", settings["obs"]!["password"]!.GetValue<string>()); // this PC's OBS password kept
        Assert.Equal("Main", settings["obs"]!["roles"]!["main"]!.GetValue<string>()); // the person's choices came along
        Assert.Equal("bg", settings["language"]!.GetValue<string>());
        Assert.True(File.Exists(Path.Combine(b, "images", Picture + ".png")));
        Assert.Contains("d-1", File.ReadAllText(Path.Combine(b, "devices.json"))); // paired phones stay paired
        // A "Before import" point of B's own keys, so the import can be undone.
        var before = target.Points.All().Single(p => p.Manifest.Reason == PointReason.BeforeImport);
        target.RestoreAsync(before.Id).GetAwaiter().GetResult();
        Assert.Equal("From B", Label(b));
    }

    [Fact]
    public void Restore_points_travel_when_ticked_and_are_marked_from_other_PC()
    {
        var a = NewConfig("a");
        var b = NewConfig("b");
        var sa = Service(a);
        sa.SaveNowAsync("Tournament keys").GetAwaiter().GetResult();
        var zip = sa.Export(includePoints: true);
        Assert.Empty(BackupService.Open(Service(a).Export(includePoints: false)).Points);

        var sb = Service(b, agentId: "pc-2");
        sb.ImportAsync(BackupService.Open(zip)).GetAwaiter().GetResult();
        var imported = sb.Points.All().Single(p => p.Manifest.Name == "Tournament keys");
        Assert.True(imported.Manifest.FromOtherPc);
        Assert.False(sb.Points.All().Single(p => p.Manifest.Reason == PointReason.BeforeImport).Manifest.FromOtherPc);
        // Importing the same file again doesn't double the list.
        sb.ImportAsync(BackupService.Open(zip)).GetAwaiter().GetResult();
        Assert.Single(sb.Points.All(), p => p.Manifest.Name == "Tournament keys");
    }

    [Fact]
    public void A_newer_format_is_refused_with_a_clear_message_and_changes_nothing()
    {
        var dir = NewConfig("a");
        var zip = Rewrite(Service(dir).Export(false), ("kopche-backup.json", """{ "format": 99, "kind": "export" }"""));
        var e = Assert.Throws<BackupException>(() => BackupService.Open(zip));
        Assert.Equal("backup.newer", e.Code);
        Assert.Contains("newer Kopche", e.Message);
        Assert.Contains("по-нов", BackupService.ErrorText(e, "bg"));
    }

    [Theory]
    [InlineData("not a zip at all")]
    [InlineData("")]
    public void A_broken_file_is_refused(string bytes)
    {
        var e = Assert.Throws<BackupException>(() => BackupService.Open(Encoding.UTF8.GetBytes(bytes)));
        Assert.Equal("backup.broken", e.Code);
    }

    [Fact]
    public void A_partial_zip_or_damaged_json_is_refused_and_nothing_changes()
    {
        var dir = NewConfig("a", keyLabel: "Keep me");
        var s = Service(dir);
        var good = s.Export(false);
        Assert.Equal("backup.broken", Assert.Throws<BackupException>(() => BackupService.Open(Drop(good, "settings/layouts/default.json"))).Code);
        Assert.Equal("backup.broken", Assert.Throws<BackupException>(() => BackupService.Open(Rewrite(good, ("settings/recipes/audio.json", "{ broken")))).Code);
        // Cut short (a download that stopped half-way).
        Assert.Equal("backup.broken", Assert.Throws<BackupException>(() => BackupService.Open(good[..(good.Length / 2)])).Code);
        Assert.Equal("Keep me", Label(dir));
        Assert.Empty(s.Points.All());
    }

    [Fact]
    public void An_older_zip_without_a_manifest_is_converted()
    {
        // A settings folder zipped by hand (format 0), inside a top folder, with the password still in it.
        var dir = NewConfig("old", keyLabel: "Old key");
        var zipPath = Path.Combine(_root, "old.zip");
        using (var z = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                z.CreateEntryFromFile(f, "Kopche/" + Path.GetRelativePath(dir, f).Replace('\\', '/'));
        var c = BackupService.Open(File.ReadAllBytes(zipPath));
        Assert.True(c.Converted);
        Assert.Equal(PointReason.Unknown, c.Manifest.Reason);
        Assert.DoesNotContain("hunter2", c.Files["settings.json"].Text());
        Assert.Single(c.Images);
        var target = NewConfig("new", keyLabel: "New key");
        Service(target).ImportAsync(c).GetAwaiter().GetResult();
        Assert.Equal("Old key", Label(target));
    }

    [Fact]
    public void A_restore_point_of_an_older_Kopche_is_listed_and_restorable()
    {
        var dir = NewConfig("a", keyLabel: "Before");
        var s = Service(dir);
        var p = s.SaveNowAsync(null).GetAwaiter().GetResult();
        // An older point: no .json next to it and no manifest in the zip.
        var path = Path.Combine(dir, "backups", p.Id + ".zip");
        File.WriteAllBytes(path, Drop(File.ReadAllBytes(path), "kopche-backup.json"));
        File.Delete(Path.Combine(dir, "backups", p.Id + ".json"));
        var listed = s.Points.All().Single();
        Assert.Equal(PointReason.Unknown, listed.Manifest.Reason);
        WriteLayout(dir, "After");
        // Format 0 inside: files at the top level of the zip under settings/ aren't found → read as a folder zip.
        var e = Record.Exception(() => s.RestoreAsync(listed.Id).GetAwaiter().GetResult());
        Assert.Null(e);
        Assert.Equal("Before", Label(dir));
    }

    // ---------- restore ----------

    [Fact]
    public void Restore_puts_the_point_back_and_can_be_undone()
    {
        var dir = NewConfig("a", keyLabel: "One");
        var s = Service(dir);
        var p = s.SaveNowAsync("Good keys").GetAwaiter().GetResult();
        WriteLayout(dir, "Two", extraKey: "extra");
        File.WriteAllText(Path.Combine(dir, "recipes", "added.json"), """{ "recipes": {} }""");
        RestoreDone? told = null;
        s.Restored += d => told = d;

        var done = s.RestoreAsync(p.Id, "en").GetAwaiter().GetResult();
        Assert.Equal("One", Label(dir));
        Assert.False(File.Exists(Path.Combine(dir, "recipes", "added.json"))); // replace everything
        Assert.Contains("hunter2", File.ReadAllText(Path.Combine(dir, "settings.json"))); // this PC's password stays
        Assert.NotNull(told);
        Assert.Equal("Good keys", done.What);

        s.RestoreAsync(done.UndoPointId!).GetAwaiter().GetResult(); // undo the restore
        Assert.Equal("Two", Label(dir));
        Assert.True(File.Exists(Path.Combine(dir, "recipes", "added.json")));
        Assert.False(Directory.Exists(Path.Combine(dir, ".restore-new")));
        Assert.False(Directory.Exists(Path.Combine(dir, ".restore-old")));
    }

    [Fact]
    public void A_locked_file_stops_the_restore_and_nothing_is_half_written()
    {
        var dir = NewConfig("a", keyLabel: "One");
        var s = Service(dir);
        var p = s.SaveNowAsync(null).GetAwaiter().GetResult();
        WriteLayout(dir, "Two");
        File.WriteAllText(Path.Combine(dir, "audio-groups.json"), """{ "groups": { "work": ["teams"] } }""");
        // Another program holds the recipe file open without sharing.
        using (new FileStream(Path.Combine(dir, "recipes", "audio.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var e = Assert.Throws<BackupException>(() => s.RestoreAsync(p.Id).GetAwaiter().GetResult());
            Assert.Equal("backup.locked", e.Code);
        }
        Assert.Equal("Two", Label(dir));
        Assert.Contains("teams", File.ReadAllText(Path.Combine(dir, "audio-groups.json")));
        Assert.True(File.Exists(Path.Combine(dir, "recipes", "audio.json")));
        Assert.False(Directory.Exists(Path.Combine(dir, ".restore-new")));
    }

    // ---------- timing rules (fake clock) ----------

    [Fact]
    public void Policy_before_during_and_finished_points()
    {
        var p = new RestorePointPolicy();
        var t = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        Assert.Equal(RestorePointPolicy.Act.SaveBefore, p.OnChange(t));
        Assert.Equal(RestorePointPolicy.Act.None, p.OnChange(t.AddMinutes(5)));
        Assert.Equal(RestorePointPolicy.Act.None, p.OnTick(t.AddMinutes(30))); // last change was at 10:05
        Assert.Equal(RestorePointPolicy.Act.None, p.OnChange(t.AddMinutes(19)));
        Assert.Equal(RestorePointPolicy.Act.SaveDuring, p.OnChange(t.AddMinutes(21)));
        Assert.Equal(RestorePointPolicy.Act.None, p.OnChange(t.AddMinutes(35)));
        Assert.Equal(RestorePointPolicy.Act.SaveDuring, p.OnChange(t.AddMinutes(41)));
        Assert.Equal(RestorePointPolicy.Act.None, p.OnTick(t.AddMinutes(70)));
        Assert.Equal(RestorePointPolicy.Act.SaveFinished, p.OnTick(t.AddMinutes(71)));
        Assert.False(p.InSession);
        Assert.Equal(RestorePointPolicy.Act.None, p.OnTick(t.AddMinutes(200)));
        Assert.Equal(RestorePointPolicy.Act.SaveBefore, p.OnChange(t.AddMinutes(201)));
    }

    [Fact]
    public void Service_makes_before_and_finished_points_with_the_right_content()
    {
        var dir = NewConfig("a", keyLabel: "Original");
        var s = Service(dir);
        s.Hint("tab:Gaming");
        WriteLayout(dir, "Edit 1");
        s.Scan();
        var before = Assert.Single(s.Points.All());
        Assert.Equal(PointReason.BeforeEdit, before.Manifest.Reason);
        Assert.Equal("Before editing · Gaming tab", BackupService.Label(before.Manifest, "en"));
        Assert.Equal("Преди промени · раздел Gaming", BackupService.Label(before.Manifest, "bg"));
        Assert.Contains("\"Original\"", SettingsArchive.Read(s.Points.ReadZip(before.Id)).Files["layouts/default.json"].Text());

        _clock.Advance(TimeSpan.FromMinutes(5));
        WriteLayout(dir, "Edit 2", extraKey: "new1");
        s.Scan();
        Assert.Single(s.Points.All()); // no point for every change

        _clock.Advance(TimeSpan.FromMinutes(29));
        s.Tick();
        Assert.Single(s.Points.All()); // only 29 min of quiet
        _clock.Advance(TimeSpan.FromMinutes(2)); // the timer fires by itself too
        var all = s.Points.All();
        Assert.Equal(2, all.Count);
        var finished = all.First();
        Assert.Equal(PointReason.Auto, finished.Manifest.Reason);
        Assert.Equal("Auto · 2 keys changed", BackupService.Label(finished.Manifest, "en"));
        Assert.Contains("\"Edit 2\"", SettingsArchive.Read(s.Points.ReadZip(finished.Id)).Files["layouts/default.json"].Text());
    }

    [Fact]
    public void A_change_that_is_undone_before_the_quiet_time_makes_no_finished_point()
    {
        var dir = NewConfig("a", keyLabel: "Original");
        var s = Service(dir);
        WriteLayout(dir, "Oops");
        s.Scan();
        WriteLayout(dir, "Original");
        s.Scan();
        _clock.Advance(TimeSpan.FromMinutes(31));
        Assert.Single(s.Points.All());
        Assert.Equal("Before editing · layouts/default.json", BackupService.Label(s.Points.All()[0].Manifest, "en"));
    }

    [Fact]
    public void Files_that_are_not_settings_never_make_points()
    {
        var dir = NewConfig("a");
        var s = Service(dir);
        File.WriteAllText(Path.Combine(dir, "devices.json"), "{}");
        File.WriteAllText(Path.Combine(dir, "apps-seen.json"), "[\"x\"]");
        // Start with Windows ticked off: a this-PC-only setting, not part of the person's keys.
        File.WriteAllText(Path.Combine(dir, "settings.json"), File.ReadAllText(Path.Combine(dir, "settings.json")).Replace("\"startAtLogin\": true", "\"startAtLogin\": false"));
        s.Scan();
        Assert.Empty(s.Points.All());
    }

    // ---------- clean-up ----------

    [Fact]
    public void Clean_up_keeps_50_automatic_one_per_day_for_30_days_and_every_named_point()
    {
        var now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        var list = new List<RestorePoint>();
        // 60 days × 3 automatic points a day, newest first; and 2 named ones long ago.
        for (var d = 0; d < 60; d++)
            for (var h = 0; h < 3; h++)
                list.Add(new RestorePoint($"a-{d}-{h}", new BackupManifest { Reason = PointReason.Auto, Created = now.AddDays(-d).AddHours(-h) }, 1));
        list.Add(new RestorePoint("named", new BackupManifest { Reason = PointReason.Auto, Name = "Mine", Kept = true, Created = now.AddDays(-300) }, 1));
        list.Add(new RestorePoint("manual", new BackupManifest { Reason = PointReason.Manual, Kept = true, Created = now.AddDays(-200) }, 1));

        var remove = RestorePointStore.ToRemove(list, now, TimeZoneInfo.Utc).Select(p => p.Id).ToHashSet();
        var kept = list.Where(p => !remove.Contains(p.Id)).ToList();
        Assert.Contains(kept, p => p.Id == "named");
        Assert.Contains(kept, p => p.Id == "manual");
        // The newest 50 (days 0–16) + the newest of each of days 17–29.
        Assert.Equal(50 + 13 + 2, kept.Count);
        Assert.Contains(kept, p => p.Id == "a-29-0");
        Assert.DoesNotContain(kept, p => p.Id == "a-29-1");
        Assert.DoesNotContain(kept, p => p.Id == "a-30-0");
    }

    [Fact]
    public void Renaming_a_point_keeps_it_and_an_empty_name_goes_back_to_the_automatic_label()
    {
        var dir = NewConfig("a");
        var s = Service(dir);
        WriteLayout(dir, "x");
        s.Scan();
        var p = s.Points.All().Single();
        Assert.True(p.Automatic);
        var renamed = s.Rename(p.Id, "  Before the tournament  ");
        Assert.Equal("Before the tournament", BackupService.Label(renamed.Manifest, "en"));
        Assert.False(s.Points.All().Single().Automatic);
        s.Rename(p.Id, "");
        Assert.True(s.Points.All().Single().Automatic);
        Assert.True(s.Delete(p.Id));
        Assert.Empty(s.Points.All());
        Assert.False(s.Delete("..\\..\\settings"));
    }

    // ---------- helpers ----------

    private static byte[] Rewrite(byte[] zip, params (string Name, string Text)[] files)
    {
        var ms = new MemoryStream();
        ms.Write(zip);
        using (var z = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
            foreach (var (name, text) in files)
            {
                z.GetEntry(name)?.Delete();
                using var w = new StreamWriter(z.CreateEntry(name).Open());
                w.Write(text);
            }
        return ms.ToArray();
    }

    private static byte[] Drop(byte[] zip, string name)
    {
        var ms = new MemoryStream();
        ms.Write(zip);
        using (var z = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true)) z.GetEntry(name)?.Delete();
        return ms.ToArray();
    }
}
