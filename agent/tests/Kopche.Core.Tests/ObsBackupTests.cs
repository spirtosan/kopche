using System.Text;
using Kopche.Core.Backup;
using Kopche.Core.Config;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Kopche.Core.Tests;

/// <summary>M26: the opt-in OBS part of backups — what goes in (never the stream key), and putting it back (OBS closed).</summary>
public sealed class ObsBackupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kopche-obsbk-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _config, _obsDir, _stream, _other;
    private readonly AgentOptions _options;

    public ObsBackupTests()
    {
        _config = Dir("Kopche");
        _obsDir = Dir("obs-studio");
        _stream = Dir("streaming");
        _other = Dir("pictures");
        Directory.CreateDirectory(Path.Combine(_config, "layouts"));
        File.WriteAllText(Path.Combine(_config, "layouts", "default.json"), """{ "name": "x", "profiles": [ { "id": "p", "name": "P", "pages": [ { "id": "p1", "keys": [] } ] } ] }""");
        File.WriteAllText(Path.Combine(_config, "settings.json"), "{}");
        _options = new AgentOptions { ConfigDir = _config };

        Directory.CreateDirectory(Path.Combine(_obsDir, "basic", "scenes"));
        Directory.CreateDirectory(Path.Combine(_obsDir, "basic", "profiles", "Main"));
        Directory.CreateDirectory(Path.Combine(_obsDir, "plugin_config", "obs-websocket"));
        File.WriteAllText(Path.Combine(_stream, "brb.png"), "BRB");
        Directory.CreateDirectory(Path.Combine(_stream, "scripts"));
        File.WriteAllText(Path.Combine(_stream, "scripts", "game.ahk"), "AHK");
        File.WriteAllText(Path.Combine(_other, "logo.png"), "LOGO");
        var brb = Path.Combine(_stream, "brb.png").Replace('\\', '/');
        var logo = Path.Combine(_other, "logo.png").Replace('\\', '/');
        File.WriteAllText(Path.Combine(_obsDir, "basic", "scenes", "Stream.json"),
            $$"""{ "name": "Stream", "sources": [ { "name": "BRB", "settings": { "file": "{{brb}}" } }, { "name": "Logo", "settings": { "file": "{{logo}}" } }, { "name": "Gone", "settings": { "file": "C:/nowhere/missing.png" } } ] }""");
        File.WriteAllText(Path.Combine(_obsDir, "basic", "scenes", "Stream.json.bak"), "old");
        File.WriteAllText(Path.Combine(_obsDir, "basic", "profiles", "Main", "basic.ini"), "[Video]\nBaseCX=1920");
        File.WriteAllText(Path.Combine(_obsDir, "basic", "profiles", "Main", "service.json"), """{ "settings": { "key": "live_SECRET_KEY" } }""");
        File.WriteAllText(Path.Combine(_obsDir, "global.ini"), "[General]");
        File.WriteAllText(Path.Combine(_obsDir, "plugin_config", "obs-websocket", "config.json"), """{ "server_password": "PW" }""");
    }

    private string Dir(string name) { var d = Path.Combine(_root, name); Directory.CreateDirectory(d); return d; }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private ObsBackup NewObs(bool running = false) =>
        new(_options, NullLogger<ObsBackup>.Instance, _obsDir) { ObsRunning = () => running };

    private static bool HasText(Dictionary<string, byte[]> files, string text) =>
        files.Values.Any(b => Encoding.UTF8.GetString(b).Contains(text, StringComparison.Ordinal));

    [Fact]
    public void Nothing_is_collected_until_the_tick_is_on()
    {
        var obs = NewObs();
        Assert.Null(obs.Collect());
        obs.Set(true, null);
        Assert.NotNull(obs.Collect());
        Assert.True(NewObs().Current.Include); // kept in obs-backup.json
    }

    [Fact]
    public void Scenes_profiles_used_pictures_and_the_stream_folder_go_in_but_never_the_stream_key_or_the_websocket_password()
    {
        var obs = NewObs();
        obs.Set(true, _stream);
        var (files, part) = obs.Collect()!.Value;
        Assert.Contains("obs/config/basic/scenes/Stream.json", files.Keys);
        Assert.Contains("obs/config/basic/profiles/Main/basic.ini", files.Keys);
        Assert.Contains("obs/config/global.ini", files.Keys);
        Assert.Contains("obs/stream/brb.png", files.Keys);            // the picture comes with the stream folder…
        Assert.Contains("obs/stream/scripts/game.ahk", files.Keys);
        Assert.DoesNotContain(files.Keys, k => k.StartsWith("obs/files/") && k.EndsWith("brb.png")); // …not twice
        Assert.Contains("obs/files/" + ObsBackup.ToZipPath(Path.Combine(_other, "logo.png")), files.Keys); // outside it: by its full path
        Assert.DoesNotContain(files.Keys, k => k.EndsWith("service.json") || k.EndsWith(".bak") || k.Contains("plugin_config"));
        Assert.False(HasText(files, "live_SECRET_KEY"));
        Assert.False(HasText(files, "PW\""));
        Assert.Equal(_stream, part.StreamFolder);
        Assert.Equal(files.Count, part.Files);
    }

    [Fact]
    public void Manual_points_and_exports_carry_obs_automatic_points_do_not()
    {
        var obs = NewObs();
        obs.Set(true, _stream);
        using var backups = new BackupService(_options, NullLogger<BackupService>.Instance, obs: obs);
        var manual = backups.SaveNowAsync(null).GetAwaiter().GetResult();
        Assert.NotNull(manual.Manifest.Obs);
        Assert.True(backups.List("en").OfType<System.Text.Json.Nodes.JsonObject>().Single(p => p["id"]!.GetValue<string>() == manual.Id)["obs"]!.GetValue<bool>());
        var export = SettingsArchive.Read(backups.Export(includePoints: false));
        Assert.True(ObsBackup.Has(export));
        Assert.Contains("OBS", BackupService.Describe(export, "en"));

        obs.Set(false, _stream);
        var plain = backups.SaveNowAsync("no obs").GetAwaiter().GetResult();
        Assert.Null(plain.Manifest.Obs);
        Assert.False(ObsBackup.Has(SettingsArchive.Read(backups.Points.ReadZip(plain.Id))));
    }

    [Fact]
    public void Putting_obs_back_needs_obs_closed_keeps_a_safety_copy_and_never_touches_the_stream_key()
    {
        var obs = NewObs();
        obs.Set(true, _stream);
        using var backups = new BackupService(_options, NullLogger<BackupService>.Instance, obs: obs);
        var point = backups.SaveNowAsync(null).GetAwaiter().GetResult();

        // After "a reinstall": scenes changed, the stream folder and the outside picture gone, a new stream key.
        var scene = Path.Combine(_obsDir, "basic", "scenes", "Stream.json");
        File.WriteAllText(scene, """{ "name": "Stream", "sources": [] }""");
        File.Delete(Path.Combine(_other, "logo.png"));
        Directory.Delete(_stream, true);
        var service = Path.Combine(_obsDir, "basic", "profiles", "Main", "service.json");
        File.WriteAllText(service, """{ "settings": { "key": "live_NEW_KEY" } }""");

        obs.ObsRunning = () => true;
        var e = Assert.Throws<BackupException>(() => backups.RestoreObs(point.Id));
        Assert.Equal("backup.obs-running", e.Code);
        Assert.Contains("Close OBS", BackupService.ErrorText(e, "en"));

        obs.ObsRunning = () => false;
        var r = backups.RestoreObs(point.Id);
        Assert.Contains("BRB", File.ReadAllText(scene));
        Assert.Equal("LOGO", File.ReadAllText(Path.Combine(_other, "logo.png")));
        Assert.Equal("AHK", File.ReadAllText(Path.Combine(_stream, "scripts", "game.ahk")));
        Assert.Contains("live_NEW_KEY", File.ReadAllText(service)); // this PC's stream key stays
        Assert.True(r.Config >= 3 && r.Files == 1 && r.Stream == 2, $"{r.Config} {r.Files} {r.Stream}");
        Assert.Contains("\"sources\": []", File.ReadAllText(Path.Combine(r.SafetyCopy, "config", "basic", "scenes", "Stream.json")));
    }

    [Fact]
    public void Put_back_OBS_from_the_tray_finds_the_newest_backup_with_obs_a_point_or_the_weekly_copy()
    {
        var obs = NewObs();
        using var backups = new BackupService(_options, NullLogger<BackupService>.Instance, obs: obs);
        var copies = Dir("copies");
        Assert.Null(backups.NewestObs(copies, "en"));                       // nothing yet
        backups.SaveNowAsync("plain").GetAwaiter().GetResult();             // tick off: no OBS part
        Assert.Null(backups.NewestObs(copies, "en"));

        obs.Set(true, _stream);
        backups.SaveNowAsync("with obs").GetAwaiter().GetResult();
        backups.SaveNowAsync("newer with obs").GetAwaiter().GetResult();
        obs.Set(false, _stream);
        backups.SaveNowAsync("newest, no obs").GetAwaiter().GetResult();
        var found = backups.NewestObs(copies, "en")!;
        Assert.NotNull(found.PointId);
        Assert.Equal("newer with obs", found.Label);         // the newest point that has OBS
        Assert.True(found.Files > 0);

        // A weekly copy made later wins; other zips in that folder are not looked at.
        obs.Set(true, _stream);
        Thread.Sleep(20);
        var copy = Path.Combine(copies, AutoCopy.FileName(DateTimeOffset.Now));
        File.WriteAllBytes(copy, backups.Export(includePoints: false));
        File.WriteAllBytes(Path.Combine(copies, "something else.zip"), backups.Export(includePoints: false));
        found = backups.NewestObs(copies, "en")!;
        Assert.Equal(copy, found.Path);
        Assert.Null(found.PointId);

        // And it can be put back from there.
        var scene = Path.Combine(_obsDir, "basic", "scenes", "Stream.json");
        File.WriteAllText(scene, """{ "name": "Stream", "sources": [] }""");
        var r = backups.RestoreObs(found);
        Assert.Contains("BRB", File.ReadAllText(scene));
        Assert.True(Directory.Exists(r.SafetyCopy));
        Assert.Null(backups.NewestObs(Path.Combine(_root, "no such folder"), "en")?.Path);
    }

    [Fact]
    public void Too_big_files_are_left_out_and_named()
    {
        var big = Path.Combine(_stream, "video.mp4");
        using (var f = File.Create(big)) f.SetLength(ObsBackup.MaxFile + 1);
        var obs = NewObs();
        obs.Set(true, _stream);
        var (files, part) = obs.Collect()!.Value;
        Assert.DoesNotContain("obs/stream/video.mp4", files.Keys);
        Assert.Contains(big, part.Skipped!);
    }
}
