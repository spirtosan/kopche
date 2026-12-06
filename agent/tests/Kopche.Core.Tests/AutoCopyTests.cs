using Kopche.Core.Backup;
using Kopche.Core.Config;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Kopche.Core.Tests;

/// <summary>M16 part 3: the weekly automatic backup copy to a folder (a local temp folder here).</summary>
public sealed class AutoCopyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kopche-autocopy-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _target;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-06T20:00:00Z"));
    private readonly AgentOptions _options;
    private readonly BackupService _backups;

    public AutoCopyTests()
    {
        _options = new AgentOptions { ConfigDir = Path.Combine(_dir, "config") };
        _options.SeedDefaults(Path.Combine(Schemas.RepoRoot, "config-examples"));
        _target = Path.Combine(_dir, "cloud", "Kopche backups");
        _backups = new BackupService(_options, NullLogger<BackupService>.Instance, _time);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private AutoCopy New() => new(_backups, _options, NullLogger<AutoCopy>.Instance, _time);

    private string[] Copies() => Directory.GetFiles(_target, AutoCopy.FilePrefix + "*.zip");

    [Fact]
    public void Turning_it_on_copies_now_then_once_a_week()
    {
        Directory.CreateDirectory(_target);
        var a = New();
        a.SetFolder(_target);
        Assert.Single(Copies());
        var contents = BackupService.Open(File.ReadAllBytes(Copies()[0]));
        Assert.Contains("layouts/default.json", contents.Files.Keys);
        Assert.Empty(contents.Points); // no restore points in the weekly copy

        _time.Advance(TimeSpan.FromDays(3));
        Assert.Null(a.Check());
        _time.Advance(TimeSpan.FromDays(4));
        Assert.NotNull(a.Check());
        Assert.Equal(2, Copies().Length);
    }

    [Fact]
    public void Only_the_last_8_copies_stay_and_other_files_are_left_alone()
    {
        Directory.CreateDirectory(_target);
        File.WriteAllText(Path.Combine(_target, "my notes.txt"), "mine");
        var a = New();
        a.SetFolder(_target);
        for (var i = 0; i < 10; i++) { _time.Advance(TimeSpan.FromDays(7)); a.Check(); }
        Assert.Equal(AutoCopy.Keep, Copies().Length);
        Assert.True(File.Exists(Path.Combine(_target, "my notes.txt")));
        var newest = Copies().Max(Path.GetFileName);
        Assert.Equal(a.Current.LastFile, newest);
    }

    [Fact]
    public void A_missing_folder_is_skipped_retried_and_reported_after_two_weeks()
    {
        var a = New();
        string? missed = null;
        a.Missed += f => missed = f;
        a.SetFolder(_target); // not there (cloud drive not signed in)
        Assert.False(Directory.Exists(_target)); // never created by the check
        _time.Advance(TimeSpan.FromDays(13));
        Assert.Null(a.Check());
        Assert.Null(missed);
        _time.Advance(TimeSpan.FromDays(1));
        a.Check();
        Assert.Equal(_target, missed);
        missed = null;
        _time.Advance(TimeSpan.FromHours(1));
        a.Check();
        Assert.Null(missed); // said once, not every hour

        Directory.CreateDirectory(_target); // back: the next hourly check writes the copy
        _time.Advance(TimeSpan.FromHours(1));
        Assert.NotNull(a.Check());
        Assert.Single(Copies());
    }

    [Fact]
    public void The_choice_is_kept_for_this_pc_only_and_survives_a_restart()
    {
        Directory.CreateDirectory(_target);
        New().SetFolder(_target);
        var again = New();
        Assert.Equal(_target, again.Folder);
        Assert.False(SettingsFiles.IsSettingsPath("auto-copy.json")); // not in exports / restore points
        again.SetFolder(null);
        Assert.Null(New().Folder);
    }
}
