using System.Globalization;
using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.State;

namespace Kopche.Plugins.Builtin;

// Live tiles (M11): keys that show a value big. The values are state like any other (truth rule): the PC
// computes them and every deck shows the same thing.

/// <summary>clock.time ("14:05"), clock.time12 ("2:05 PM"), clock.date ("04.12"): the PC's clock, changes once a minute.</summary>
public sealed class ClockStateProvider : IStateProvider, IDisposable
{
    private static readonly HashSet<string> Known = ["clock.time", "clock.time12", "clock.date"];
    private readonly Func<DateTime> _now;
    private readonly Timer? _timer;

    public ClockStateProvider() : this(() => DateTime.Now, startTimer: true) { }

    /// <summary>Tests pass their own clock and call <see cref="Tick"/>.</summary>
    public ClockStateProvider(Func<DateTime> now, bool startTimer)
    {
        _now = now;
        if (startTimer) _timer = new Timer(_ => { Tick(); Schedule(); });
        Schedule();
    }

    public string Root => "clock";
    public event Action? Changed;

    public string? Check(StateRef r) =>
        !Known.Contains(r.Name) ? $"unknown state key '{r.Name}'" : r.Arg != null ? $"'{r.Name}' takes no argument" : null;

    public object? Read(StateRef r)
    {
        var t = _now();
        return r.Name switch
        {
            "clock.time" => t.ToString("HH:mm", CultureInfo.InvariantCulture),
            "clock.time12" => t.ToString("h:mm tt", CultureInfo.InvariantCulture),
            "clock.date" => t.ToString("dd.MM", CultureInfo.InvariantCulture),
            _ => null,
        };
    }

    public void Tick() => Changed?.Invoke();

    /// <summary>Fires just after the next minute starts (re-armed each time, so it never drifts).</summary>
    private void Schedule()
    {
        if (_timer == null) return;
        var now = _now();
        var next = now.AddSeconds(60 - now.Second).AddMilliseconds(-now.Millisecond + 50);
        _timer.Change(next - now, Timeout.InfiniteTimeSpan);
    }

    public void Dispose() => _timer?.Dispose();
}

/// <summary>A tile that only shows something (clock, PC stats): pressing it does nothing.</summary>
public sealed class TileShowPlugin(string id) : IActionPlugin
{
    public PluginInfo Info { get; } = new(id, "tile");
    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct) => Task.FromResult(StepResult.Success);
}

/// <summary>
/// Timers, stopwatches and counters shown on tiles. One instance per agent: every deck sees the same ones.
/// Timers and stopwatches live in memory; counters are kept in counters.json (they survive a restart).
/// While anything runs, <see cref="Changed"/> fires once a second.
/// </summary>
public sealed class TileTimers : IDisposable
{
    private sealed class Clock { public TimeSpan Total; public TimeSpan Banked; public DateTime? Since; }

    private readonly Func<DateTime> _now;
    private readonly string? _countersFile;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Clock> _timers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Clock> _watches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _counters = new(StringComparer.Ordinal);
    private readonly Timer? _ticker;

    public event Action? Changed;

    public TileTimers(Kopche.Core.Config.AgentOptions options) : this(() => DateTime.UtcNow, Path.Combine(options.ConfigDir, "counters.json"), startTicker: true) { }

    public TileTimers(Func<DateTime> utcNow, string? countersFile, bool startTicker)
    {
        _now = utcNow;
        _countersFile = countersFile;
        if (startTicker) _ticker = new Timer(_ => Tick());
        try
        {
            if (countersFile != null && File.Exists(countersFile) &&
                JsonNode.Parse(File.ReadAllText(countersFile)) is JsonObject o)
                foreach (var (name, v) in o)
                    if (v is JsonValue jv && jv.TryGetValue<long>(out var n)) _counters[name] = n;
        }
        catch (Exception) { /* a broken file starts the counters from 0 */ }
    }

    // ---------- reading ----------

    /// <summary>Time left: "4:59", "1:02:03"; the full time when it has not started.</summary>
    public string TimerLeft(string name, TimeSpan whenNew)
    {
        lock (_gate)
        {
            if (!_timers.TryGetValue(name, out var t)) return Format(whenNew);
            var left = t.Total - Elapsed(t);
            return Format(left < TimeSpan.Zero ? TimeSpan.Zero : left, roundUp: true);
        }
    }

    public bool TimerRunning(string name) { lock (_gate) return _timers.TryGetValue(name, out var t) && t.Since != null && !Done(t); }
    public bool TimerDone(string name) { lock (_gate) return _timers.TryGetValue(name, out var t) && Done(t); }
    public string StopwatchTime(string name) { lock (_gate) return Format(_watches.TryGetValue(name, out var w) ? Elapsed(w) : TimeSpan.Zero); }
    public bool StopwatchRunning(string name) { lock (_gate) return _watches.TryGetValue(name, out var w) && w.Since != null; }
    public long Counter(string name) { lock (_gate) return _counters.GetValueOrDefault(name); }

    // ---------- changing ----------

    /// <summary>New or done → start from the full time; running → pause; paused → go on.</summary>
    public void TimerToggle(string name, TimeSpan total)
    {
        lock (_gate)
        {
            if (!_timers.TryGetValue(name, out var t) || Done(t)) _timers[name] = new Clock { Total = total, Since = _now() };
            else Pause(t);
        }
        Changed?.Invoke();
        Rearm();
    }

    public void TimerReset(string name) { lock (_gate) _timers.Remove(name); Changed?.Invoke(); Rearm(); }

    public void StopwatchToggle(string name)
    {
        lock (_gate)
        {
            if (!_watches.TryGetValue(name, out var w)) _watches[name] = new Clock { Since = _now() };
            else Pause(w);
        }
        Changed?.Invoke();
        Rearm();
    }

    public void StopwatchReset(string name) { lock (_gate) _watches.Remove(name); Changed?.Invoke(); Rearm(); }

    public void CounterAdd(string name, long step) { lock (_gate) { _counters[name] = _counters.GetValueOrDefault(name) + step; Save(); } Changed?.Invoke(); }
    public void CounterReset(string name) { lock (_gate) { _counters.Remove(name); Save(); } Changed?.Invoke(); }

    /// <summary>Once a second while something runs (tests call it by hand).</summary>
    public void Tick()
    {
        Changed?.Invoke();
        Rearm();
    }

    // ---------- helpers ----------

    private TimeSpan Elapsed(Clock c) => c.Banked + (c.Since is { } s ? _now() - s : TimeSpan.Zero);
    private bool Done(Clock t) => Elapsed(t) >= t.Total;

    private void Pause(Clock c)
    {
        if (c.Since is { } s) { c.Banked += _now() - s; c.Since = null; }
        else c.Since = _now();
    }

    /// <summary>Ticks 4× a second while a clock runs (the shown second never lags), none when all are still.</summary>
    private void Rearm()
    {
        if (_ticker == null) return;
        bool any;
        lock (_gate) any = _timers.Values.Any(t => t.Since != null && !Done(t)) || _watches.Values.Any(w => w.Since != null);
        _ticker.Change(any ? TimeSpan.FromMilliseconds(250) : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private void Save()
    {
        if (_countersFile == null) return;
        try
        {
            var o = new JsonObject();
            foreach (var (k, v) in _counters) o[k] = v;
            File.WriteAllText(_countersFile, o.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        catch (IOException) { /* next change tries again */ }
    }

    /// <summary>"4:59" under an hour, "1:02:03" above. A timer rounds up, so it shows 0:00 only when it is done.</summary>
    public static string Format(TimeSpan t, bool roundUp = false)
    {
        var s = roundUp ? (long)Math.Ceiling(t.TotalSeconds - 0.001) : (long)t.TotalSeconds;
        if (s < 0) s = 0;
        return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
    }

    public void Dispose() => _ticker?.Dispose();
}

/// <summary>timer.left('name|minutes|seconds') · timer.running('name') · timer.done('name').</summary>
public sealed class TimerStateProvider : IStateProvider
{
    private readonly TileTimers _t;
    public TimerStateProvider(TileTimers t) { _t = t; t.Changed += () => Changed?.Invoke(); }
    public string Root => "timer";
    public event Action? Changed;
    public string? Check(StateRef r) => r.Name is "timer.left" or "timer.running" or "timer.done" ? (r.Arg == null ? $"'{r.Name}' needs the timer name" : null) : $"unknown state key '{r.Name}'";
    public object? Read(StateRef r) => r.Name switch
    {
        "timer.left" => _t.TimerLeft(TileArgs.Name(r.Arg), TileArgs.Duration(r.Arg)),
        "timer.running" => _t.TimerRunning(TileArgs.Name(r.Arg)),
        "timer.done" => _t.TimerDone(TileArgs.Name(r.Arg)),
        _ => null,
    };
}

/// <summary>stopwatch.time('name') · stopwatch.running('name').</summary>
public sealed class StopwatchStateProvider : IStateProvider
{
    private readonly TileTimers _t;
    public StopwatchStateProvider(TileTimers t) { _t = t; t.Changed += () => Changed?.Invoke(); }
    public string Root => "stopwatch";
    public event Action? Changed;
    public string? Check(StateRef r) => r.Name is "stopwatch.time" or "stopwatch.running" ? (r.Arg == null ? $"'{r.Name}' needs the stopwatch name" : null) : $"unknown state key '{r.Name}'";
    public object? Read(StateRef r) => r.Name == "stopwatch.time" ? _t.StopwatchTime(TileArgs.Name(r.Arg)) : _t.StopwatchRunning(TileArgs.Name(r.Arg));
}

/// <summary>counter.value('name').</summary>
public sealed class CounterStateProvider : IStateProvider
{
    private readonly TileTimers _t;
    public CounterStateProvider(TileTimers t) { _t = t; t.Changed += () => Changed?.Invoke(); }
    public string Root => "counter";
    public event Action? Changed;
    public string? Check(StateRef r) => r.Name == "counter.value" ? (r.Arg == null ? "'counter.value' needs the counter name" : null) : $"unknown state key '{r.Name}'";
    public object? Read(StateRef r) => (double)_t.Counter(TileArgs.Name(r.Arg));
}

/// <summary>State arguments of tiles: "name", or for a timer "name|minutes|seconds" (its full time, shown before it starts).</summary>
internal static class TileArgs
{
    public static string Name(string? arg) => (arg ?? "").Split('|')[0];

    public static TimeSpan Duration(string? arg)
    {
        var p = (arg ?? "").Split('|');
        double N(int i) => p.Length > i && double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
        var t = TimeSpan.FromMinutes(N(1)) + TimeSpan.FromSeconds(N(2));
        return t > TimeSpan.Zero ? t : TimeSpan.FromMinutes(5);
    }
}

/// <summary>timer.toggle: tap = start / pause / go on, mode "reset" (the suggested long press) = back to the full time.</summary>
public sealed class TimerPlugin(TileTimers timers) : IActionPlugin
{
    public PluginInfo Info { get; } = new("timer.toggle", "tile");
    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var name = Param.OptString(step, "name") ?? "timer";
        var seconds = (Param.OptInt(step, "minutes") ?? 5) * 60 + (Param.OptInt(step, "seconds") ?? 0);
        if (seconds <= 0) throw Param.Invalid("minutes", "must give a time above 0");
        if (Param.OptString(step, "mode") == "reset") timers.TimerReset(name);
        else timers.TimerToggle(name, TimeSpan.FromSeconds(seconds));
        return Task.FromResult(StepResult.Success);
    }
}

public sealed class StopwatchPlugin(TileTimers timers) : IActionPlugin
{
    public PluginInfo Info { get; } = new("stopwatch.toggle", "tile");
    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var name = Param.OptString(step, "name") ?? "stopwatch";
        if (Param.OptString(step, "mode") == "reset") timers.StopwatchReset(name);
        else timers.StopwatchToggle(name);
        return Task.FromResult(StepResult.Success);
    }
}

public sealed class CounterPlugin(TileTimers timers) : IActionPlugin
{
    public PluginInfo Info { get; } = new("counter.add", "tile");
    public Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var name = Param.OptString(step, "name") ?? "counter";
        if (Param.OptString(step, "mode") == "reset") timers.CounterReset(name);
        else timers.CounterAdd(name, Param.OptInt(step, "step") ?? 1);
        return Task.FromResult(StepResult.Success);
    }
}

/// <summary>
/// pc.cpu / pc.ram / pc.gpu (% load) and pc.gpu.temp (°C) as numbers; pc.show('cpu'|'ram'|'gpu'|'gpu-temp') as tile
/// text ("23%", "61°"); pc.hot('…') true when it is high (amber key). Read every 2 s; unavailable when this PC
/// cannot tell (no NVIDIA card → GPU values grey). pc.cpu.temp / 'cpu-temp' need the Kopche.Sensors helper, offered on first use.
/// </summary>
public sealed class PcStatsProvider : IStateProvider, IDisposable
{
    public static readonly string[] Kinds = ["cpu", "ram", "gpu", "gpu-temp", "cpu-temp"];
    private static readonly Dictionary<string, double> HotAbove = new() { ["cpu"] = 90, ["ram"] = 90, ["gpu"] = 95, ["gpu-temp"] = 80, ["cpu-temp"] = 85 };

    private readonly Kopche.Core.Platform.ISystemStats _stats;
    private readonly Kopche.Core.Platform.ISensorSetup? _setup;
    private readonly Timer? _timer;
    private volatile Kopche.Core.Platform.PcStats _now = new(null, null, null, null);

    public PcStatsProvider(Kopche.Core.Platform.ISystemStats stats, Kopche.Core.Platform.ISensorSetup setup) : this(stats, TimeSpan.FromSeconds(2), setup) { }

    /// <summary>Tests pass <see cref="Timeout.InfiniteTimeSpan"/> and call <see cref="Poll"/>.</summary>
    public PcStatsProvider(Kopche.Core.Platform.ISystemStats stats, TimeSpan every, Kopche.Core.Platform.ISensorSetup? setup = null)
    {
        _stats = stats;
        _setup = setup;
        Poll();
        if (every != Timeout.InfiniteTimeSpan) _timer = new Timer(_ => Poll(), null, every, every);
    }

    public string Root => "pc";
    public event Action? Changed;

    public void Poll()
    {
        Kopche.Core.Platform.PcStats s;
        try { s = _stats.Read(); } catch (Exception) { return; }
        static double? R(double? v) => v is { } d ? Math.Round(d) : null;
        var rounded = new Kopche.Core.Platform.PcStats(R(s.Cpu), R(s.Ram), R(s.Gpu), R(s.GpuTemp), R(s.CpuTemp));
        if (rounded == _now) return;
        _now = rounded;
        Changed?.Invoke();
    }

    public string? Check(StateRef r) => r.Name switch
    {
        "pc.cpu" or "pc.ram" or "pc.gpu" or "pc.gpu.temp" or "pc.cpu.temp" => r.Arg != null ? $"'{r.Name}' takes no argument" : null,
        "pc.show" or "pc.hot" => Kinds.Contains(r.Arg) ? null : $"'{r.Name}' needs one of: {string.Join(", ", Kinds)}",
        _ => $"unknown state key '{r.Name}'",
    };

    public object? Read(StateRef r)
    {
        var kind = r.Name switch { "pc.cpu" => "cpu", "pc.ram" => "ram", "pc.gpu" => "gpu", "pc.gpu.temp" => "gpu-temp", "pc.cpu.temp" => "cpu-temp", _ => r.Arg };
        var s = _now;
        double? v = kind switch { "cpu" => s.Cpu, "ram" => s.Ram, "gpu" => s.Gpu, "gpu-temp" => s.GpuTemp, "cpu-temp" => s.CpuTemp, _ => null };
        if (v == null && kind == "cpu-temp") _setup?.Offer(askAgain: false); // a tile wants it: offer the helper (once)
        if (v is not { } n) return Unavailable.Value;
        return r.Name switch
        {
            "pc.show" => kind is "gpu-temp" or "cpu-temp" ? $"{n:0}°" : $"{n:0}%",
            "pc.hot" => n > HotAbove[kind!],
            _ => n,
        };
    }

    public void Dispose() => _timer?.Dispose();
}
