using Kopche.Core.Config;
using Kopche.Plugins.Builtin;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kopche.Core.Tests;

/// <summary>Mute rules against a fake audio service (docs/plugins.md §3 Audio).</summary>
public sealed class AudioGroupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kopche-groups-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakeAudioService _audio = new();

    public AudioGroupTests()
    {
        Directory.CreateDirectory(_dir);
        File.Copy(Path.Combine(Schemas.RepoRoot, "config-examples", "audio-groups.json"), Path.Combine(_dir, "audio-groups.json"));
    }

    private AudioGroups NewGroups() => new(_audio, new AgentOptions { ConfigDir = _dir }, NullLogger<AudioGroups>.Instance);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void Group_toggle_mutes_all_when_any_is_unmuted_else_unmutes_all()
    {
        _audio.StartApp("teams.exe");
        _audio.StartApp("zoom.exe", muted: true);
        using var g = NewGroups();
        Assert.False(g.IsMuted("work"));
        Assert.True(g.SetGroupMute("work", null, sticky: false));
        Assert.True(_audio.App("teams.exe").Muted && _audio.App("zoom.exe").Muted);
        Assert.True(g.IsMuted("work"));
        Assert.False(g.SetGroupMute("work", null, sticky: false));
        Assert.False(_audio.App("teams.exe").Muted || _audio.App("zoom.exe").Muted);
    }

    [Fact]
    public void Sticky_group_mute_catches_apps_started_later_and_survives_a_restart()
    {
        using (var g = NewGroups())
        {
            g.SetGroupMute("music", true, sticky: true);
            Assert.True(g.IsMuted("music")); // even with no music app running yet
            _audio.StartApp("spotify.exe");
            Assert.True(_audio.App("spotify.exe").Muted);
        }
        using var again = NewGroups(); // agent restart: state.json
        Assert.True(again.IsMuted("music"));
        again.SetGroupMute("music", false, sticky: true);
        Assert.False(_audio.App("spotify.exe").Muted);
        _audio.StartApp("spotify2.exe");
        Assert.False(_audio.App("spotify2.exe").Muted);
    }

    [Fact]
    public void Work_mode_mutes_everything_else_and_unmutes_only_what_it_muted()
    {
        _audio.StartApp("teams.exe");
        _audio.StartApp("spotify.exe");
        _audio.StartApp("vlc.exe", muted: true); // muted by the user before work mode
        _audio.StartApp(AudioGroups.SystemSounds);
        using var g = NewGroups();
        g.SetMuteExcept("work", true, sticky: true);
        Assert.True(g.IsExceptMuted("work"));
        Assert.False(_audio.App("teams.exe").Muted);
        Assert.True(_audio.App("spotify.exe").Muted);
        Assert.False(_audio.App(AudioGroups.SystemSounds).Muted); // notifications still sound
        _audio.StartApp("fortnite.exe"); // started during work mode → muted at once
        Assert.True(_audio.App("fortnite.exe").Muted);

        g.SetMuteExcept("work", false, sticky: true);
        Assert.False(g.IsExceptMuted("work"));
        Assert.False(_audio.App("spotify.exe").Muted);
        Assert.False(_audio.App("fortnite.exe").Muted);
        Assert.True(_audio.App("vlc.exe").Muted); // the user's own mute is kept
    }

    [Fact]
    public void Unknown_group_is_reported_and_apps_seen_are_recorded()
    {
        using (var g = NewGroups())
        {
            Assert.Null(g.IsMuted("nope"));
            var e = Assert.Throws<Kopche.Core.Platform.ActionException>(() => g.SetGroupMute("nope", true, true));
            Assert.Equal("audio.group-not-found", e.Code);
            _audio.StartApp("discord.exe");
        }
        Assert.Contains("discord.exe", File.ReadAllText(Path.Combine(_dir, "apps-seen.json")));
    }
}

public class AudioSettingsTests
{
    [Fact]
    public void Speakers_can_be_a_list_of_real_devices_and_the_schema_accepts_it()
    {
        const string json = """{ "audio": { "speakers": ["Speakers (Realtek(R) Audio)", "Headset"] } }""";
        Assert.Null(Schemas.Validate(json, "config/settings.schema.json"));
        Assert.NotNull(Schemas.Validate("""{ "audio": { "speakers": [] } }""", "config/settings.schema.json"));

        var dir = Path.Combine(Path.GetTempPath(), "kopche-settings-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "settings.json"), json);
        var o = new AgentOptions { ConfigDir = dir };
        o.LoadSettingsFile();
        Assert.Equal(["Speakers (Realtek(R) Audio)", "Headset"], o.SpeakerDevices!);
        Assert.Null(o.MicDevices);
        Directory.Delete(dir, true);
    }
}
