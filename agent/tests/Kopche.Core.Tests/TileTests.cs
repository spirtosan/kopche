using Kopche.Core.State;
using Kopche.Plugins.Builtin;

namespace Kopche.Core.Tests;

/// <summary>M11 tiles: timers, stopwatches and counters with a hand-moved clock.</summary>
public class TileTests : IDisposable
{
    private DateTime _now = new(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _dir = Directory.CreateTempSubdirectory("kopche-tiles").FullName;
    private TileTimers New() => new(() => _now, Path.Combine(_dir, "counters.json"), startTicker: false);
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Timer_counts_down_pauses_goes_on_and_is_done_at_zero()
    {
        var t = New();
        Assert.Equal("1:30", t.TimerLeft("tea", TimeSpan.FromSeconds(90)));
        t.TimerToggle("tea", TimeSpan.FromSeconds(90));
        _now = _now.AddSeconds(10.4);
        Assert.Equal("1:20", t.TimerLeft("tea", default));
        Assert.True(t.TimerRunning("tea"));
        t.TimerToggle("tea", TimeSpan.FromSeconds(90)); // pause
        _now = _now.AddMinutes(5);
        Assert.Equal("1:20", t.TimerLeft("tea", default));
        Assert.False(t.TimerRunning("tea"));
        t.TimerToggle("tea", TimeSpan.FromSeconds(90)); // go on
        _now = _now.AddSeconds(80);
        Assert.Equal("0:00", t.TimerLeft("tea", default));
        Assert.True(t.TimerDone("tea"));
        Assert.False(t.TimerRunning("tea"));
        t.TimerToggle("tea", TimeSpan.FromSeconds(90)); // done → starts again from the full time
        Assert.Equal("1:30", t.TimerLeft("tea", default));
        t.TimerReset("tea");
        Assert.Equal("2:00", t.TimerLeft("tea", TimeSpan.FromMinutes(2)));
        Assert.False(t.TimerDone("tea"));
    }

    [Fact]
    public void Stopwatch_counts_up_and_shows_hours()
    {
        var t = New();
        Assert.Equal("0:00", t.StopwatchTime("sw"));
        t.StopwatchToggle("sw");
        _now = _now.AddHours(1).AddSeconds(62);
        Assert.Equal("1:01:02", t.StopwatchTime("sw"));
        t.StopwatchToggle("sw");
        _now = _now.AddHours(3);
        Assert.Equal("1:01:02", t.StopwatchTime("sw"));
        t.StopwatchReset("sw");
        Assert.Equal("0:00", t.StopwatchTime("sw"));
    }

    [Fact]
    public void Counters_survive_a_restart()
    {
        var t = New();
        t.CounterAdd("deaths", 1);
        t.CounterAdd("deaths", 1);
        t.CounterAdd("wins", 5);
        Assert.Equal(2, New().Counter("deaths"));
        t.CounterReset("deaths");
        Assert.Equal(0, New().Counter("deaths"));
        Assert.Equal(5, New().Counter("wins"));
    }

    [Fact]
    public void Timer_state_reads_its_full_time_from_the_argument()
    {
        var p = new TimerStateProvider(New());
        Assert.Equal("2:30", p.Read(new StateRef("timer.left", "tea|2|30")));
        Assert.Equal("5:00", p.Read(new StateRef("timer.left", "tea")));
        Assert.NotNull(p.Check(new StateRef("timer.left")));
        Assert.Null(p.Check(new StateRef("timer.done", "tea")));
    }

    private sealed class FakeStats : Kopche.Core.Platform.ISystemStats
    {
        public Kopche.Core.Platform.PcStats Now = new(12.4, 47, null, null);
        public Kopche.Core.Platform.PcStats Read() => Now;
    }

    [Fact]
    public void Pc_stats_show_text_numbers_hot_and_grey_without_a_gpu()
    {
        var fake = new FakeStats();
        var p = new PcStatsProvider(fake, Timeout.InfiniteTimeSpan);
        Assert.Equal("12%", p.Read(new StateRef("pc.show", "cpu")));
        Assert.Equal(47.0, p.Read(new StateRef("pc.ram")));
        Assert.Same(Unavailable.Value, p.Read(new StateRef("pc.show", "gpu-temp"))); // no NVIDIA card → grey key
        Assert.NotNull(p.Check(new StateRef("pc.show", "disk")));

        var fired = 0;
        p.Changed += () => fired++;
        fake.Now = new(12.2, 47, 99, 85); // CPU rounds to the same 12
        p.Poll();
        Assert.Equal(1, fired);
        Assert.Equal("85°", p.Read(new StateRef("pc.show", "gpu-temp")));
        Assert.Equal(true, p.Read(new StateRef("pc.hot", "gpu-temp")));
        p.Poll(); // nothing changed → no event
        Assert.Equal(1, fired);
    }

    private sealed class FakeSetup : Kopche.Core.Platform.ISensorSetup
    {
        public int Offers;
        public void Offer(bool askAgain) => Offers++;
    }

    [Fact]
    public void Cpu_temperature_offers_the_helper_when_missing_then_shows_degrees()
    {
        var fake = new FakeStats();
        var setup = new FakeSetup();
        var p = new PcStatsProvider(fake, Timeout.InfiniteTimeSpan, setup);
        Assert.Null(p.Check(new StateRef("pc.show", "cpu-temp")));
        Assert.Same(Unavailable.Value, p.Read(new StateRef("pc.show", "cpu-temp"))); // no helper yet → grey, and ask
        Assert.True(setup.Offers > 0);

        fake.Now = new(12, 47, null, null, 63.4); // the helper answers
        p.Poll();
        var before = setup.Offers;
        Assert.Equal("63°", p.Read(new StateRef("pc.show", "cpu-temp")));
        Assert.Equal(false, p.Read(new StateRef("pc.hot", "cpu-temp")));
        Assert.Equal(63.0, p.Read(new StateRef("pc.cpu.temp")));
        Assert.Equal(before, setup.Offers); // working → no more asking
    }

    private sealed class FakeMedia : Kopche.Core.Platform.IMediaService
    {
        public Kopche.Core.Platform.NowPlaying? Current { get; set; }
        public Dictionary<string, byte[]> Arts { get; } = new();
        public event Action? Changed;
        public void Raise() => Changed?.Invoke();
        public byte[]? Art(string hash) => Arts.GetValueOrDefault(hash);
        public Task SendAsync(Kopche.Core.Platform.MediaCommand command, CancellationToken ct) => Task.CompletedTask;
        public void Dispose() { }
    }

    private static (string hash, byte[] bytes) Png(byte b)
    {
        byte[] bytes = [0x89, 0x50, 0x4E, 0x47, b];
        return (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant(), bytes);
    }

    [Fact]
    public void Album_art_is_stored_for_the_decks_and_the_old_one_removed()
    {
        var media = new FakeMedia();
        var p = new MediaStateProvider(media, new Kopche.Core.Config.AgentOptions { ConfigDir = _dir });
        var (h1, b1) = Png(1);
        var (h2, b2) = Png(2);
        media.Arts[h1] = b1;
        media.Arts[h2] = b2;

        media.Current = new(true, "Song 1", "A", "spotify", h1);
        media.Raise();
        Assert.Equal(h1, p.Read(new StateRef("media.art")));
        Assert.True(File.Exists(Path.Combine(_dir, "images", h1 + ".png")));

        media.Current = new(true, "Song 2", "A", "spotify", h2);
        media.Raise();
        Assert.Equal(h2, p.Read(new StateRef("media.art")));
        Assert.False(File.Exists(Path.Combine(_dir, "images", h1 + ".png")));

        media.Current = new(true, "Radio", null, "spotify", null); // no picture → the key shows its icon
        media.Raise();
        Assert.Null(p.Read(new StateRef("media.art")));
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "images")));
    }
}
